using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using Content.Application;

namespace Content.Infrastructure;

/// <summary>Content:Assets settings. Provider S3 (MinIO in production) or File (development, tests).</summary>
public sealed class AssetStorageOptions
{
    public const string Section = "Content:Assets";
    public string Provider { get; set; } = "File";
    /// <summary>File: the folder (a separate disk in production would use S3/MinIO instead).</summary>
    public string RootPath { get; set; } = "/var/lib/eduplatform/content-assets";
    /// <summary>S3: e.g. http://minio:9000 (path-style addressing, as MinIO serves it).</summary>
    public string? Endpoint { get; set; }
    public string Bucket { get; set; } = "content-assets";
    public string Region { get; set; } = "us-east-1";
    public string? AccessKey { get; set; }
    public string? SecretKey { get; set; }
}

/// <summary>Development and tests: the content-addressed keys as files under one folder.</summary>
public sealed class FileAssetStorage(AssetStorageOptions options) : IAssetStorage
{
    private string PathOf(string key)
    {
        if (key.Contains("..", StringComparison.Ordinal) || Path.IsPathRooted(key)) throw new ArgumentException("Invalid key.", nameof(key));
        return Path.Combine(options.RootPath, key.Replace('/', Path.DirectorySeparatorChar));
    }

    public Task<bool> ExistsAsync(string key, CancellationToken cancellationToken) => Task.FromResult(File.Exists(PathOf(key)));

    public async Task PutAsync(string key, Stream content, long length, string mediaType, CancellationToken cancellationToken)
    {
        var path = PathOf(key);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temp = path + "." + Guid.NewGuid().ToString("N") + ".part";
        await using (var file = File.Create(temp)) await content.CopyToAsync(file, cancellationToken);
        File.Move(temp, path, overwrite: true);
    }

    public Task<Stream?> OpenAsync(string key, CancellationToken cancellationToken)
    {
        var path = PathOf(key);
        return Task.FromResult<Stream?>(File.Exists(path) ? File.OpenRead(path) : null);
    }

    public Task DeleteAsync(string key, CancellationToken cancellationToken)
    {
        File.Delete(PathOf(key));
        return Task.CompletedTask;
    }
}

/// <summary>
/// MinIO / S3 with path-style addressing and AWS Signature Version 4 (PUT, GET, HEAD, DELETE only). Kept small on purpose: the service
/// stores immutable, content-addressed objects and needs no other S3 feature. The bucket is created on first use.
/// </summary>
public sealed class S3AssetStorage(HttpClient http, AssetStorageOptions options, TimeProvider clock) : IAssetStorage
{
    private const string EmptySha256 = "e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855";
    private int _bucketReady;

    public async Task<bool> ExistsAsync(string key, CancellationToken ct)
    {
        await EnsureBucketAsync(ct);
        using var response = await SendAsync(HttpMethod.Head, key, null, EmptySha256, null, ct);
        if (response.StatusCode == HttpStatusCode.NotFound) return false;
        Ensure(response, "HEAD");
        return true;
    }

    public async Task PutAsync(string key, Stream content, long length, string mediaType, CancellationToken ct)
    {
        await EnsureBucketAsync(ct);
        // The payload hash is part of the signature; the content-addressed key is the SHA-256 of the same bytes, but a
        // stream may only be read once, so it is hashed here and sent from a seekable copy.
        var seekable = content.CanSeek ? content : await CopyAsync(content, ct);
        seekable.Position = 0;
        var sha = Convert.ToHexString(await SHA256.HashDataAsync(seekable, ct)).ToLowerInvariant();
        seekable.Position = 0;
        var body = new StreamContent(seekable);
        body.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue(mediaType);
        body.Headers.ContentLength = seekable.Length;
        using var response = await SendAsync(HttpMethod.Put, key, body, sha, null, ct);
        Ensure(response, "PUT");
    }

    public async Task<Stream?> OpenAsync(string key, CancellationToken ct)
    {
        await EnsureBucketAsync(ct);
        var response = await SendAsync(HttpMethod.Get, key, null, EmptySha256, HttpCompletionOption.ResponseHeadersRead, ct);
        if (response.StatusCode == HttpStatusCode.NotFound) { response.Dispose(); return null; }
        Ensure(response, "GET");
        return await response.Content.ReadAsStreamAsync(ct);
    }

    public async Task DeleteAsync(string key, CancellationToken ct)
    {
        await EnsureBucketAsync(ct);
        using var response = await SendAsync(HttpMethod.Delete, key, null, EmptySha256, null, ct);
        if (response.StatusCode == HttpStatusCode.NotFound) return;
        Ensure(response, "DELETE");
    }

    private async Task EnsureBucketAsync(CancellationToken ct)
    {
        if (Volatile.Read(ref _bucketReady) == 1) return;
        using (var head = await SendAsync(HttpMethod.Head, null, null, EmptySha256, null, ct))
        {
            if (head.IsSuccessStatusCode) { Volatile.Write(ref _bucketReady, 1); return; }
        }
        using var created = await SendAsync(HttpMethod.Put, null, null, EmptySha256, null, ct);
        if (!created.IsSuccessStatusCode && created.StatusCode != HttpStatusCode.Conflict) Ensure(created, "PUT bucket");
        Volatile.Write(ref _bucketReady, 1);
    }

    private Task<HttpResponseMessage> SendAsync(HttpMethod method, string? key, HttpContent? content, string payloadSha256,
        HttpCompletionOption? completion, CancellationToken ct)
    {
        var endpoint = new Uri((options.Endpoint ?? throw new InvalidOperationException("Content:Assets:Endpoint is not set.")).TrimEnd('/') + "/");
        var path = "/" + Uri.EscapeDataString(options.Bucket) + (key is null ? "" : "/" + string.Join('/', key.Split('/').Select(Uri.EscapeDataString)));
        var request = new HttpRequestMessage(method, new Uri(endpoint, path.TrimStart('/'))) { Content = content };
        Sign(request, path, payloadSha256);
        return http.SendAsync(request, completion ?? HttpCompletionOption.ResponseContentRead, ct);
    }

    /// <summary>AWS Signature Version 4 over host, x-amz-content-sha256 and x-amz-date.</summary>
    internal void Sign(HttpRequestMessage request, string canonicalPath, string payloadSha256)
    {
        var accessKey = options.AccessKey ?? throw new InvalidOperationException("Content:Assets:AccessKey is not set.");
        var secretKey = options.SecretKey ?? throw new InvalidOperationException("Content:Assets:SecretKey is not set.");
        var now = clock.GetUtcNow().UtcDateTime;
        var amzDate = now.ToString("yyyyMMdd'T'HHmmss'Z'", CultureInfo.InvariantCulture);
        var date = now.ToString("yyyyMMdd", CultureInfo.InvariantCulture);
        var host = request.RequestUri!.IsDefaultPort ? request.RequestUri.Host : $"{request.RequestUri.Host}:{request.RequestUri.Port}";
        request.Headers.Host = host;
        request.Headers.Add("x-amz-content-sha256", payloadSha256);
        request.Headers.Add("x-amz-date", amzDate);
        const string signedHeaders = "host;x-amz-content-sha256;x-amz-date";
        var canonical = $"{request.Method.Method}\n{canonicalPath}\n\nhost:{host}\nx-amz-content-sha256:{payloadSha256}\nx-amz-date:{amzDate}\n\n{signedHeaders}\n{payloadSha256}";
        var scope = $"{date}/{options.Region}/s3/aws4_request";
        var toSign = $"AWS4-HMAC-SHA256\n{amzDate}\n{scope}\n{Hex(SHA256.HashData(Encoding.UTF8.GetBytes(canonical)))}";
        var key = Hmac(Hmac(Hmac(Hmac(Encoding.UTF8.GetBytes("AWS4" + secretKey), date), options.Region), "s3"), "aws4_request");
        var signature = Hex(Hmac(key, toSign));
        request.Headers.TryAddWithoutValidation("Authorization",
            $"AWS4-HMAC-SHA256 Credential={accessKey}/{scope}, SignedHeaders={signedHeaders}, Signature={signature}");
    }

    private static byte[] Hmac(byte[] key, string data) => HMACSHA256.HashData(key, Encoding.UTF8.GetBytes(data));
    private static string Hex(byte[] bytes) => Convert.ToHexString(bytes).ToLowerInvariant();

    private static async Task<Stream> CopyAsync(Stream content, CancellationToken ct)
    {
        var copy = new MemoryStream();
        await content.CopyToAsync(copy, ct);
        return copy;
    }

    private static void Ensure(HttpResponseMessage response, string what)
    {
        if (!response.IsSuccessStatusCode)
            throw new InvalidOperationException($"Object storage refused {what}: {(int)response.StatusCode}.");
    }
}
