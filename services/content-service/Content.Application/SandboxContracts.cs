using System.Security.Cryptography;
using System.Text;

namespace Content.Application;

/// <summary>
/// ADR-002 rule 7, F4 (09.12.2026): HTML5 and H5P activities run only from a separate sandbox origin (e.g. sandbox.eduivme.com),
/// never from the studio's or the platform's own, inside an iframe without same-origin rights. The sandbox has no session:
/// each address carries a short-lived signed token for one package.
/// </summary>
public sealed class SandboxOptions
{
    public const string Section = "Content:Sandbox";
    /// <summary>The public address of the sandbox endpoint, e.g. https://sandbox.eduivme.com/api/content/sandbox.</summary>
    public string BaseUrl { get; set; } = "http://localhost:5012/api/content/sandbox";
    /// <summary>The only host the sandbox answers on; empty in development (any host).</summary>
    public string? Host { get; set; }
    public string SigningKey { get; set; } = string.Empty;
    /// <summary>Where the panel serves the H5P standalone player (vendor/h5p/ of the admin panel).</summary>
    public string H5PPlayerBase { get; set; } = "http://localhost:4200/vendor/h5p/";
    /// <summary>Origins that may frame the sandbox (the admin panel, later the student apps).</summary>
    public string FrameAncestors { get; set; } = "http://localhost:4200";
    public int TokenMinutes { get; set; } = 120;
    /// <summary>
    /// ADR-004 L1.1: the public address of the student media endpoint, e.g. https://sandbox.eduivme.com/api/content/media.
    /// Empty: next to <see cref="BaseUrl"/> (…/api/content/media).
    /// </summary>
    public string? MediaBaseUrl { get; set; }

    public string ResolvedMediaBaseUrl => !string.IsNullOrWhiteSpace(MediaBaseUrl) ? MediaBaseUrl.TrimEnd('/')
        : BaseUrl.TrimEnd('/').EndsWith("/sandbox", StringComparison.Ordinal)
            ? BaseUrl.TrimEnd('/')[..^"/sandbox".Length] + "/media"
            : BaseUrl.TrimEnd('/') + "/media";
}

public sealed record SandboxUrl(string Url, DateTime ExpiresAt, string Kind);

/// <summary>Signs and checks sandbox tokens: {asset:N}.{expiry unix}.{HMAC-SHA256 base64url}.</summary>
public sealed class SandboxTokens(SandboxOptions options, TimeProvider clock)
{
    public (string Token, DateTime ExpiresAt) Issue(Guid assetId)
    {
        var expires = clock.GetUtcNow().AddMinutes(Math.Clamp(options.TokenMinutes, 5, 24 * 60));
        var payload = $"{assetId:N}.{expires.ToUnixTimeSeconds()}";
        return ($"{payload}.{Sign(payload)}", expires.UtcDateTime);
    }

    public Guid? Check(string token)
    {
        var parts = token.Split('.');
        if (parts.Length != 3 || !Guid.TryParseExact(parts[0], "N", out var asset) || !long.TryParse(parts[1], out var expiry)) return null;
        if (clock.GetUtcNow().ToUnixTimeSeconds() > expiry) return null;
        var expected = Encoding.ASCII.GetBytes(Sign($"{parts[0]}.{parts[1]}"));
        return CryptographicOperations.FixedTimeEquals(expected, Encoding.ASCII.GetBytes(parts[2])) ? asset : null;
    }

    private string Sign(string payload)
    {
        if (options.SigningKey.Length < 32) throw new InvalidOperationException("Content:Sandbox:SigningKey must be at least 32 characters.");
        var mac = HMACSHA256.HashData(Encoding.UTF8.GetBytes(options.SigningKey), Encoding.UTF8.GetBytes(payload));
        return Convert.ToBase64String(mac).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    }
}

/// <summary>
/// ADR-004 L1.1: signed addresses for a student's device to fetch one file (or one video's HLS files). Same form as the
/// sandbox tokens, signed for another purpose, so a sandbox token never opens a file and a file token never a package.
/// </summary>
public sealed class MediaTokens(SandboxOptions options, TimeProvider clock)
{
    private const string Purpose = "media:";

    public (string Token, DateTime ExpiresAt) Issue(Guid assetId)
    {
        var expires = clock.GetUtcNow().AddMinutes(Math.Clamp(options.TokenMinutes, 5, 24 * 60));
        var payload = $"{assetId:N}.{expires.ToUnixTimeSeconds()}";
        return ($"{payload}.{Sign(payload)}", expires.UtcDateTime);
    }

    public Guid? Check(string token)
    {
        var parts = token.Split('.');
        if (parts.Length != 3 || !Guid.TryParseExact(parts[0], "N", out var asset) || !long.TryParse(parts[1], out var expiry)) return null;
        if (clock.GetUtcNow().ToUnixTimeSeconds() > expiry) return null;
        var expected = Encoding.ASCII.GetBytes(Sign($"{parts[0]}.{parts[1]}"));
        return CryptographicOperations.FixedTimeEquals(expected, Encoding.ASCII.GetBytes(parts[2])) ? asset : null;
    }

    private string Sign(string payload)
    {
        if (options.SigningKey.Length < 32) throw new InvalidOperationException("Content:Sandbox:SigningKey must be at least 32 characters.");
        var mac = HMACSHA256.HashData(Encoding.UTF8.GetBytes(options.SigningKey), Encoding.UTF8.GetBytes(Purpose + payload));
        return Convert.ToBase64String(mac).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    }
}
