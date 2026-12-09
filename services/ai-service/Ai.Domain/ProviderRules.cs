using System.Net;
using System.Net.Sockets;

namespace Ai.Domain;

/// <summary>Address checks and the self-hosted / cloud decision (ported from ai_teach `SaglayiciKurallari`).</summary>
public static class ProviderRules
{
    /// <summary>True for an absolute http(s) address; the result has no trailing slash.</summary>
    public static bool TryNormalizeUrl(string? address, out string normalized)
    {
        normalized = (address ?? "").Trim().TrimEnd('/');
        return Uri.TryCreate(normalized, UriKind.Absolute, out var uri)
            && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps)
            && !string.IsNullOrEmpty(uri.Host);
    }

    /// <summary>
    /// The named clouds are always "Cloud". An OpenAI compatible server is "SelfHosted" only on this machine, a private
    /// network address (the WireGuard tunnel to the GPU server) or a dot-less container name; any other address is a cloud.
    /// </summary>
    public static ProviderHosting HostingFor(ProviderKind kind, string normalizedUrl)
    {
        if (kind != ProviderKind.OpenAiCompatible) return ProviderHosting.Cloud;
        var host = new Uri(normalizedUrl).Host.Trim('[', ']');
        if (host.Equals("localhost", StringComparison.OrdinalIgnoreCase)
            || host.EndsWith(".localhost", StringComparison.OrdinalIgnoreCase)
            || host.EndsWith(".local", StringComparison.OrdinalIgnoreCase)
            || host.EndsWith(".internal", StringComparison.OrdinalIgnoreCase))
            return ProviderHosting.SelfHosted;
        if (IPAddress.TryParse(host, out var ip))
            return IsPrivate(ip) ? ProviderHosting.SelfHosted : ProviderHosting.Cloud;
        return host.Contains('.') ? ProviderHosting.Cloud : ProviderHosting.SelfHosted;
    }

    private static bool IsPrivate(IPAddress ip)
    {
        if (IPAddress.IsLoopback(ip)) return true;
        if (ip.AddressFamily == AddressFamily.InterNetworkV6) return ip.IsIPv6LinkLocal || ip.IsIPv6UniqueLocal;
        var b = ip.GetAddressBytes();
        return b[0] == 10
            || (b[0] == 172 && b[1] >= 16 && b[1] <= 31)
            || (b[0] == 192 && b[1] == 168)
            || (b[0] == 169 && b[1] == 254)
            || (b[0] == 100 && b[1] >= 64 && b[1] <= 127);
    }
}
