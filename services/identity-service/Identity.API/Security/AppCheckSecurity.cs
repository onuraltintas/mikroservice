using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace Identity.API.Security;

/// <summary>
/// The maxkoç and maxkampüs mobile apps cannot solve the web CAPTCHA, so they prove themselves with Firebase App Check instead.
/// Off until the Firebase project is set; the web protection does not change.
/// </summary>
public sealed record AppCheckOptions
{
    public const string SectionName = "AppCheck";

    public bool Enabled { get; init; }
    /// <summary>The Firebase project number (digits), not the project id.</summary>
    public string? ProjectNumber { get; init; }
    /// <summary>Firebase app ids of the mobile apps (maxkoç, maxkampüs), e.g. "1:1234567890:android:abc123".</summary>
    public string[] AppIds { get; init; } = [];

    public AppCheckOptions Validate()
    {
        if (!Enabled) return this;
        var number = ProjectNumber?.Trim();
        var apps = (AppIds ?? []).Where(id => !string.IsNullOrWhiteSpace(id)).Select(id => id.Trim()).ToArray();
        if (string.IsNullOrEmpty(number) || !number.All(char.IsAsciiDigit))
            throw new InvalidOperationException("App Check project number must be configured.");
        if (apps.Length == 0 || apps.Any(id => !id.StartsWith($"1:{number}:", StringComparison.Ordinal)))
            throw new InvalidOperationException("App Check app ids must be configured and belong to the project.");
        return this with { ProjectNumber = number, AppIds = apps };
    }
}

public static class AppCheckRules
{
    /// <summary>Only the sign-in and recovery calls the app makes; registration stays on the web.</summary>
    public static bool Covers(PathString path) => path.Value?.TrimEnd('/').ToLowerInvariant()
        is "/api/auth/coaching/login" or "/api/auth/course-management/login" or "/api/auth/forgot-password"
            or "/api/auth/resend-verification-email";
}

public interface IAppCheckVerifier
{
    Task<bool> VerifyAsync(string token, CancellationToken cancellationToken);
}

/// <summary>Checks the token's signature with Firebase's public keys, and its issuer, project, app and lifetime.</summary>
public sealed class FirebaseAppCheckVerifier(
    HttpClient httpClient,
    AppCheckOptions options,
    TimeProvider clock,
    ILogger<FirebaseAppCheckVerifier> logger) : IAppCheckVerifier
{
    private static readonly TimeSpan KeyLifetime = TimeSpan.FromHours(6), RefreshInterval = TimeSpan.FromMinutes(5);
    private readonly SemaphoreSlim _gate = new(1, 1);
    private IReadOnlyList<SecurityKey> _keys = [];
    private DateTimeOffset _loadedAt = DateTimeOffset.MinValue, _triedAt = DateTimeOffset.MinValue;

    public async Task<bool> VerifyAsync(string token, CancellationToken cancellationToken)
    {
        if (!options.Enabled || string.IsNullOrWhiteSpace(token) || token.Length > 4096) return false;
        var handler = new JsonWebTokenHandler();
        string keyId;
        try { keyId = handler.ReadJsonWebToken(token).Kid; }
        catch (ArgumentException) { return false; }

        var now = clock.GetUtcNow();
        var result = await handler.ValidateTokenAsync(token, new TokenValidationParameters
        {
            ValidIssuer = $"https://firebaseappcheck.googleapis.com/{options.ProjectNumber}",
            ValidAudience = $"projects/{options.ProjectNumber}",
            ValidAlgorithms = [SecurityAlgorithms.RsaSha256],
            ValidTypes = ["JWT"],
            IssuerSigningKeys = await KeysAsync(keyId, now, cancellationToken),
            TryAllIssuerSigningKeys = false,
            RequireSignedTokens = true,
            RequireExpirationTime = true,
            LifetimeValidator = (notBefore, expires, _, _) =>
                expires > now.UtcDateTime && (notBefore is null || notBefore <= now.UtcDateTime.AddMinutes(1)),
        });
        var accepted = result.IsValid
            && options.AppIds.Contains((result.SecurityToken as JsonWebToken)?.Subject, StringComparer.Ordinal);
        if (!accepted) logger.LogInformation("App Check token rejected: {Reason}.", result.Exception?.GetType().Name ?? "UnknownApp");
        return accepted;
    }

    /// <summary>Keys are kept for six hours; an unknown key id asks again, at most every five minutes.</summary>
    private async Task<IReadOnlyList<SecurityKey>> KeysAsync(string? keyId, DateTimeOffset now, CancellationToken cancellationToken)
    {
        bool Usable() => now - _loadedAt < KeyLifetime && _keys.Any(key => key.KeyId == keyId);
        if (Usable()) return _keys;
        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (Usable() || now - _triedAt < RefreshInterval) return _keys;
            _triedAt = now;
            var json = await httpClient.GetStringAsync("v1/jwks", cancellationToken);
            _keys = [.. new JsonWebKeySet(json).GetSigningKeys()];
            _loadedAt = now;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            _triedAt = DateTimeOffset.MinValue;
            throw;
        }
        catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException or ArgumentException)
        {
            // Keys already loaded stay in use; without any the request is refused.
            logger.LogWarning("Firebase App Check keys could not be loaded.");
        }
        finally { _gate.Release(); }
        return _keys;
    }
}
