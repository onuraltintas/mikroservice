using System.Net;
using Content.Application;
using Content.Domain;
using Content.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace Content.API;

/// <summary>
/// ADR-002 F4: the sandbox. Anonymous, but only with a signed token for one package, only on the sandbox host, and every answer
/// tells the browser to run it in a sandbox (no same-origin rights, no cookies of the platform) and who may frame it.
/// </summary>
public static class SandboxEndpoints
{
    public const string H5PPlayer = "__player.html";

    public static void MapSandboxEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/content/sandbox/{token}/{**path}", async (string token, string? path, HttpContext context, SandboxTokens tokens,
            SandboxOptions options, ContentDbContext db, IAssetStorage storage, CancellationToken cancellationToken) =>
        {
            if (!string.IsNullOrEmpty(options.Host) && !string.Equals(context.Request.Host.Host, options.Host, StringComparison.OrdinalIgnoreCase))
                return Results.NotFound();
            if (tokens.Check(token) is not { } assetId) return Results.StatusCode((int)HttpStatusCode.Forbidden);
            var relative = PackageRules.SafePath(WebUtility.UrlDecode(path ?? "") is { Length: > 0 } p ? p : "index.html");
            if (relative is null) return Results.NotFound();
            var package = await db.Packages.AsNoTracking().FirstOrDefaultAsync(x => x.AssetId == assetId, cancellationToken);
            if (package is null) return Results.NotFound();

            var headers = context.Response.Headers;
            headers["Content-Security-Policy"] = $"sandbox allow-scripts allow-popups allow-forms allow-modals; frame-ancestors {options.FrameAncestors}; " +
                $"default-src 'self' data: blob: 'unsafe-inline' 'unsafe-eval' {Origin(options.H5PPlayerBase)}";
            headers["Access-Control-Allow-Origin"] = "*"; // the sandboxed page has an opaque origin
            headers["X-Content-Type-Options"] = "nosniff";
            headers["Referrer-Policy"] = "no-referrer";
            headers.CacheControl = "private, max-age=300";

            if (relative == H5PPlayer && package.Kind == PackageKind.H5P)
                return Results.Content(PlayerHtml(options.H5PPlayerBase, package.Title), "text/html; charset=utf-8");
            var mediaType = PackageRules.MediaType(relative);
            if (mediaType is null || await storage.OpenAsync(ContentPackage.Folder(assetId) + relative, cancellationToken) is not { } stream) return Results.NotFound();
            return Results.Stream(stream, mediaType.StartsWith("text/", StringComparison.Ordinal) ? mediaType + "; charset=utf-8" : mediaType);
        }).AllowAnonymous();
    }

    /// <summary>
    /// ADR-004 L1.1: a student's device fetches a file (image, audio, PDF, captions) or a video's HLS files with a signed token
    /// from the learning service. No session; never sniffed as something else; on the sandbox host when one is set.
    /// </summary>
    public static void MapMediaEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/content/media/{token}/file", async (string token, HttpContext context, MediaTokens tokens, SandboxOptions options,
            IContentAssets assets, CancellationToken cancellationToken) =>
        {
            if (!OnSandboxHost(context, options)) return Results.NotFound();
            if (tokens.Check(token) is not { } assetId) return Results.StatusCode((int)HttpStatusCode.Forbidden);
            if (await assets.OpenAsync(assetId, cancellationToken) is not { } opened) return Results.NotFound();
            MediaHeaders(context.Response, "private, max-age=3600");
            return Results.Stream(opened.Content, opened.Asset.MediaType);
        }).AllowAnonymous();
        app.MapGet("/api/content/media/{token}/hls/{**path}", async (string token, string path, HttpContext context, MediaTokens tokens,
            SandboxOptions options, IAssetStorage storage, CancellationToken cancellationToken) =>
        {
            if (!OnSandboxHost(context, options) || !HlsFile.IsMatch(path)) return Results.NotFound();
            if (tokens.Check(token) is not { } assetId) return Results.StatusCode((int)HttpStatusCode.Forbidden);
            if (await storage.OpenAsync(MediaJob.Folder(assetId) + path, cancellationToken) is not { } stream) return Results.NotFound();
            MediaHeaders(context.Response, path.EndsWith(".m3u8", StringComparison.Ordinal) ? "private, no-cache" : "private, max-age=3600");
            return Results.Stream(stream, Content.API.Media.MediaWorker.HlsMediaType(path));
        }).AllowAnonymous();
    }

    /// <summary>The file names the worker writes: master.m3u8, 720p/index.m3u8, 720p/seg_0001.ts.</summary>
    private static readonly System.Text.RegularExpressions.Regex HlsFile = new(@"^([0-9]{3,4}p/)?[A-Za-z0-9_-]{1,40}\.(m3u8|ts)$");

    private static bool OnSandboxHost(HttpContext context, SandboxOptions options) =>
        string.IsNullOrEmpty(options.Host) || string.Equals(context.Request.Host.Host, options.Host, StringComparison.OrdinalIgnoreCase);

    private static void MediaHeaders(HttpResponse response, string cacheControl)
    {
        response.Headers.CacheControl = cacheControl;
        response.Headers["X-Content-Type-Options"] = "nosniff";
        response.Headers["Content-Security-Policy"] = "default-src 'none'; sandbox";
        response.Headers["Access-Control-Allow-Origin"] = "*"; // the student apps' players fetch with XHR; the token is the key
        response.Headers["Referrer-Policy"] = "no-referrer";
    }

    /// <summary>The H5P standalone player page; the content is the package folder next to it (h5pJsonPath ".").</summary>
    public static string PlayerHtml(string playerBase, string? title)
    {
        var b = WebUtility.HtmlEncode(playerBase.EndsWith('/') ? playerBase : playerBase + "/");
        return $$"""
            <!doctype html><html lang="tr"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width, initial-scale=1">
            <title>{{WebUtility.HtmlEncode(title ?? "H5P")}}</title><script src="{{b}}main.bundle.js"></script>
            <style>html,body{margin:0;padding:0}</style></head>
            <body><div id="h5p"></div><script>
            new H5PStandalone.H5P(document.getElementById('h5p'), { h5pJsonPath: '.', frameJs: '{{b}}frame.bundle.js', frameCss: '{{b}}styles/h5p.css', fullScreen: true });
            </script></body></html>
            """;
    }

    private static string Origin(string url) => Uri.TryCreate(url, UriKind.Absolute, out var uri) ? uri.GetLeftPart(UriPartial.Authority) : "";
}
