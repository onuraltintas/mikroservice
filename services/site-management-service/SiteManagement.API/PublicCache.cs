using System.Security.Cryptography;
using System.Text.Json;

namespace SiteManagement.API;

/// <summary>
/// 28.11.2026: public answers the admin edits (company details, site content). They used to say "keep for 5 minutes", so
/// a change reached the site up to 5 minutes later. Now the browser asks every time ("no-cache") and an unchanged answer
/// is a bodiless 304 thanks to the ETag, so a change shows on the next page load.
/// </summary>
public static class PublicCache
{
    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    public static IResult Json<T>(HttpContext http, T value)
    {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(value, Web);
        var etag = "\"" + Convert.ToHexString(SHA256.HashData(bytes))[..32] + "\"";
        http.Response.Headers.CacheControl = "no-cache";
        http.Response.Headers.ETag = etag;
        var sent = http.Request.Headers.IfNoneMatch.ToString();
        if (sent.Length > 0 && sent.Split(',').Any(t => t.Trim() == etag || t.Trim() == "W/" + etag))
            return Results.StatusCode(StatusCodes.Status304NotModified);
        return Results.Bytes(bytes, "application/json; charset=utf-8");
    }
}
