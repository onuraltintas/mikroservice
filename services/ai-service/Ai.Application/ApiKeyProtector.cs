using System.Security.Cryptography;
using System.Text;

namespace Ai.Application;

/// <summary>
/// Provider keys at rest: AES-256-GCM with a key derived from the deployment secret AI_KEY_ENCRYPTION_KEY. The stored
/// value is "v1." + base64(nonce | tag | ciphertext). Losing the secret means the keys are entered again in the panel;
/// they are never readable from a database copy alone.
/// </summary>
public sealed class ApiKeyProtector : IApiKeyProtector
{
    public const string SettingName = "AI_KEY_ENCRYPTION_KEY";
    public const int MinimumSecretLength = 32;
    private const string Prefix = "v1.";
    private readonly byte[] _key;

    public ApiKeyProtector(string secret)
    {
        if (string.IsNullOrWhiteSpace(secret) || Encoding.UTF8.GetByteCount(secret) < MinimumSecretLength)
            throw new InvalidOperationException($"{SettingName} must be set to at least {MinimumSecretLength} characters.");
        _key = SHA256.HashData(Encoding.UTF8.GetBytes("eduplatform.ai.provider-key.v1:" + secret));
    }

    public string Protect(string apiKey)
    {
        var nonce = RandomNumberGenerator.GetBytes(AesGcm.NonceByteSizes.MaxSize);
        var plain = Encoding.UTF8.GetBytes(apiKey);
        var cipher = new byte[plain.Length];
        var tag = new byte[AesGcm.TagByteSizes.MaxSize];
        using var aes = new AesGcm(_key, tag.Length);
        aes.Encrypt(nonce, plain, cipher, tag);
        return Prefix + Convert.ToBase64String([.. nonce, .. tag, .. cipher]);
    }

    public string? Unprotect(string? cipher)
    {
        if (string.IsNullOrEmpty(cipher)) return null;
        if (!cipher.StartsWith(Prefix, StringComparison.Ordinal)) throw new CryptographicException("Unknown provider key format.");
        var bytes = Convert.FromBase64String(cipher[Prefix.Length..]);
        var nonceSize = AesGcm.NonceByteSizes.MaxSize;
        var tagSize = AesGcm.TagByteSizes.MaxSize;
        if (bytes.Length < nonceSize + tagSize) throw new CryptographicException("Provider key is truncated.");
        var plain = new byte[bytes.Length - nonceSize - tagSize];
        using var aes = new AesGcm(_key, tagSize);
        aes.Decrypt(bytes.AsSpan(0, nonceSize), bytes.AsSpan(nonceSize + tagSize), bytes.AsSpan(nonceSize, tagSize), plain);
        return Encoding.UTF8.GetString(plain);
    }
}
