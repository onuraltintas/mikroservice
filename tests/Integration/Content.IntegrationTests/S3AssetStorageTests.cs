using System.Text;
using Content.Infrastructure;
using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Containers;

namespace Content.IntegrationTests;

/// <summary>ADR-002 F1: the S3 client (AWS Signature Version 4, path-style) against a real MinIO, as production runs it.</summary>
public sealed class S3AssetStorageTests : IAsyncLifetime
{
    private const string User = "content-tests";
    private const string Secret = "content-tests-secret-0123456789";
    // MinIO withdrew its own images from Docker Hub and quay.io in September 2026; Chainguard publishes a free, patched build
    // (runs as a non-root user, so the data folder is one that user can write).
    private readonly IContainer _minio = new ContainerBuilder("cgr.dev/chainguard/minio:latest")
        .WithCommand("server", "/tmp/minio-data")
        .WithEnvironment("MINIO_ROOT_USER", User)
        .WithEnvironment("MINIO_ROOT_PASSWORD", Secret)
        .WithPortBinding(9000, true)
        .WithWaitStrategy(Wait.ForUnixContainer().UntilHttpRequestIsSucceeded(request => request.ForPort(9000).ForPath("/minio/health/live")))
        .Build();

    public Task InitializeAsync() => _minio.StartAsync();
    public Task DisposeAsync() => _minio.DisposeAsync().AsTask();

    private S3AssetStorage Storage(string secret = Secret) => new(new HttpClient(), new AssetStorageOptions
    {
        Provider = "S3", Endpoint = $"http://{_minio.Hostname}:{_minio.GetMappedPublicPort(9000)}", Bucket = "content-assets",
        AccessKey = User, SecretKey = secret
    }, TimeProvider.System);

    [Fact]
    public async Task Objects_are_written_found_and_read_back_and_a_wrong_key_is_refused()
    {
        var storage = Storage();
        var bytes = ContentApiTests.Png(7);
        const string key = "ab/abcdef0123456789abcdef0123456789abcdef0123456789abcdef01234567";
        Assert.False(await storage.ExistsAsync(key, default));
        await storage.PutAsync(key, new MemoryStream(bytes), bytes.Length, "image/png", default);
        Assert.True(await storage.ExistsAsync(key, default));
        await using (var read = await storage.OpenAsync(key, default))
        {
            Assert.NotNull(read);
            using var copy = new MemoryStream();
            await read.CopyToAsync(copy);
            Assert.Equal(bytes, copy.ToArray());
        }
        Assert.Null(await storage.OpenAsync("00/missing", default));

        // A stream that cannot seek is copied first (the signature covers the payload hash).
        var text = Encoding.UTF8.GetBytes("%PDF-1.4 test");
        await Storage().PutAsync("cd/pdf", new NonSeekable(text), text.Length, "application/pdf", default);
        Assert.True(await storage.ExistsAsync("cd/pdf", default));

        await Assert.ThrowsAsync<InvalidOperationException>(() => Storage("wrong-secret-0123456789").ExistsAsync(key, default));
    }

    private sealed class NonSeekable(byte[] bytes) : MemoryStream(bytes)
    {
        public override bool CanSeek => false;
    }
}
