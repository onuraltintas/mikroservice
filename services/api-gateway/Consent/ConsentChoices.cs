using System.Collections.Concurrent;
using System.Diagnostics.Metrics;
using System.Text.Json;
using System.Text.RegularExpressions;
using EduPlatform.Gateway.RateLimiting;

namespace EduPlatform.Gateway.Consent;

/// <summary>
/// Anonymous tally of first cookie-banner choices on the public sites (18.12.2026). No cookie, IP address or identifier
/// is kept: a choice only increments counters labelled with the site, the choice, the device type, the referring site
/// and the first path segment. The Telegram bot reads them from Prometheus as
/// <c>eduplatform_gateway_consent_choices_total</c>, <c>eduplatform_gateway_consent_sources_total</c> and
/// <c>eduplatform_gateway_consent_pages_total</c> to estimate the visitors Google Analytics cannot see.
/// </summary>
public sealed partial class ConsentChoices : IDisposable
{
    public const string Path = "/api/consent-choice";
    public const string Accepted = "kabul";
    public const string Refused = "ret";
    public const string OtherPage = "diger";
    internal const int MaxBodyBytes = 1024;
    internal const int MaxPagesPerSite = 40;
    internal static readonly string[] Devices = ["telefon", "tablet", "bilgisayar"];
    internal static readonly string[] OtherSources = ["google", "yandex", "site-ici", "dogrudan", "diger"];

    private static readonly IReadOnlyDictionary<string, string> Sites = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        ["eduivme.com"] = "eduivme",
        ["maxkoc.com"] = "maxkoc",
        ["masterhizliokuma.com"] = "masterhizliokuma",
        ["maxkampus.com"] = "maxkampus",
        ["maxogren.com"] = "maxogren",
        ["maxogren.eduivme.com"] = "maxogren",
        ["onalsitetakip.com"] = "onalsitetakip"
    };

    // Host suffixes of well-known referrers; anything else is "diger", so the label set stays small.
    private static readonly (string Suffix, string Source)[] KnownSources =
    [
        ("instagram.com", "instagram"), ("facebook.com", "facebook"), ("fb.com", "facebook"), ("fb.me", "facebook"),
        ("t.co", "x"), ("twitter.com", "x"), ("x.com", "x"), ("youtube.com", "youtube"), ("youtu.be", "youtube"),
        ("linkedin.com", "linkedin"), ("lnkd.in", "linkedin"), ("bing.com", "bing"), ("whatsapp.com", "whatsapp"),
        ("wa.me", "whatsapp"), ("chatgpt.com", "chatgpt"), ("openai.com", "chatgpt"), ("duckduckgo.com", "duckduckgo"),
        ("tiktok.com", "tiktok"), ("pinterest.com", "pinterest")
    ];

    private readonly Meter _meter;
    private readonly Counter<long> _choices;
    private readonly Counter<long> _sources;
    private readonly Counter<long> _pages;
    private readonly ConcurrentDictionary<string, ConcurrentDictionary<string, byte>> _seenPages = new();

    public ConsentChoices()
    {
        _meter = new Meter(GatewayMetrics.MeterName);
        _choices = _meter.CreateCounter<long>("eduplatform.gateway.consent.choices", unit: "{choice}",
            description: "First cookie-banner choices on the public sites, by site, choice and device type.");
        _sources = _meter.CreateCounter<long>("eduplatform.gateway.consent.sources", unit: "{choice}",
            description: "First cookie-banner choices by the site the visitor came from.");
        _pages = _meter.CreateCounter<long>("eduplatform.gateway.consent.pages", unit: "{choice}",
            description: "First cookie-banner choices by the first path segment of the page.");
        StartAtZero();
    }

    /// <summary>
    /// Every site, choice, device and source starts at 0. Prometheus' increase() cannot see the first value of a new
    /// series, so without this the first choice of each combination (and every choice after a restart) went uncounted.
    /// </summary>
    private void StartAtZero()
    {
        var sources = KnownSources.Select(known => known.Source).Concat(OtherSources).Distinct().ToArray();
        foreach (var site in Sites.Values.Distinct())
        foreach (var choice in new[] { Accepted, Refused })
        {
            var siteTag = new KeyValuePair<string, object?>("site", site);
            var choiceTag = new KeyValuePair<string, object?>("choice", choice);
            foreach (var device in Devices) _choices.Add(0, siteTag, choiceTag, new KeyValuePair<string, object?>("device", device));
            foreach (var source in sources) _sources.Add(0, siteTag, choiceTag, new KeyValuePair<string, object?>("source", source));
        }
    }

    /// <summary>Counts one choice; anything malformed, from another address or from a crawler is ignored.</summary>
    public async Task RecordAsync(HttpContext context)
    {
        var request = context.Request;
        var site = SiteOf(request.Headers["X-Forwarded-Host"].FirstOrDefault() ?? request.Host.Host);
        var device = DeviceOf(request.Headers.UserAgent.ToString());
        if (site is null || device is null || request.ContentLength > MaxBodyBytes) return;

        var buffer = new char[MaxBodyBytes + 1];
        using var reader = new StreamReader(request.Body);
        var length = await reader.ReadBlockAsync(buffer, context.RequestAborted);
        if (length > MaxBodyBytes) return;

        string? choice, page, source;
        try
        {
            using var body = JsonDocument.Parse(buffer.AsMemory(0, length));
            choice = ChoiceOf(Text(body.RootElement, "choice"));
            page = Text(body.RootElement, "page");
            source = Text(body.RootElement, "source");
        }
        catch (JsonException)
        {
            return;
        }
        if (choice is null) return;

        Count(site, choice, device, SourceOf(source), PageOf(site, page));
    }

    internal void Count(string site, string choice, string device, string source, string page)
    {
        var siteTag = new KeyValuePair<string, object?>("site", site);
        var choiceTag = new KeyValuePair<string, object?>("choice", choice);
        _choices.Add(1, siteTag, choiceTag, new KeyValuePair<string, object?>("device", device));
        _sources.Add(1, siteTag, choiceTag, new KeyValuePair<string, object?>("source", source));
        _pages.Add(1, siteTag, choiceTag, new KeyValuePair<string, object?>("page", page));
    }

    /// <summary>The site key of a public address (with or without "www."), or null for any other address.</summary>
    public static string? SiteOf(string? host)
    {
        var name = Hostname(host);
        return Sites.TryGetValue(name, out var site) ? site : null;
    }

    public static string? ChoiceOf(string? value) => value switch
    {
        "granted" => Accepted,
        "denied" => Refused,
        _ => null
    };

    /// <summary>telefon, tablet or bilgisayar from the User-Agent, which is not kept; null for crawlers.</summary>
    public static string? DeviceOf(string? userAgent)
    {
        var agent = userAgent ?? string.Empty;
        if (agent.Length == 0 || CrawlerPattern().IsMatch(agent)) return null;
        var android = agent.Contains("Android", StringComparison.OrdinalIgnoreCase);
        if (agent.Contains("iPad", StringComparison.OrdinalIgnoreCase)
            || agent.Contains("Tablet", StringComparison.OrdinalIgnoreCase)
            || (android && !agent.Contains("Mobile", StringComparison.OrdinalIgnoreCase)))
            return "tablet";
        if (android || agent.Contains("iPhone", StringComparison.OrdinalIgnoreCase) || agent.Contains("Mobi", StringComparison.OrdinalIgnoreCase))
            return "telefon";
        return "bilgisayar";
    }

    /// <summary>A short name of the referring site's host: google, instagram, ... site-ici, dogrudan or diger.</summary>
    public static string SourceOf(string? referrerHost)
    {
        var host = Hostname(referrerHost);
        if (host.Length == 0) return "dogrudan";
        if (Sites.ContainsKey(host)) return "site-ici";
        if (host.StartsWith("google.", StringComparison.Ordinal) || host.Contains(".google.", StringComparison.Ordinal)) return "google";
        if (host.StartsWith("yandex.", StringComparison.Ordinal) || host.Contains(".yandex.", StringComparison.Ordinal)) return "yandex";
        foreach (var (suffix, source) in KnownSources)
        {
            if (host == suffix || host.EndsWith("." + suffix, StringComparison.Ordinal)) return source;
        }
        return "diger";
    }

    /// <summary>The first path segment ("anasayfa" for "/"); at most <see cref="MaxPagesPerSite"/> names per site.</summary>
    public string PageOf(string site, string? segment)
    {
        var page = (segment ?? string.Empty).Trim().Trim('/').ToLowerInvariant();
        if (page.Length == 0) return "anasayfa";
        if (!PagePattern().IsMatch(page)) return OtherPage;
        var seen = _seenPages.GetOrAdd(site, _ => new ConcurrentDictionary<string, byte>());
        if (seen.ContainsKey(page)) return page;
        return seen.Count < MaxPagesPerSite && seen.TryAdd(page, 0) ? page : OtherPage;
    }

    private static string Hostname(string? host)
    {
        var name = (host ?? string.Empty).Trim().ToLowerInvariant().Split(':')[0].TrimEnd('.');
        foreach (var prefix in new[] { "www.", "m.", "l.", "lm.", "mobile." })
        {
            if (name.StartsWith(prefix, StringComparison.Ordinal)) return name[prefix.Length..];
        }
        return name;
    }

    private static string? Text(JsonElement body, string name) =>
        body.ValueKind == JsonValueKind.Object && body.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    [GeneratedRegex("^[a-z0-9-]{1,32}$")]
    private static partial Regex PagePattern();

    [GeneratedRegex("bot|crawl|spider|slurp|preview|headless|lighthouse", RegexOptions.IgnoreCase)]
    private static partial Regex CrawlerPattern();

    public void Dispose() => _meter.Dispose();
}

public static class ConsentChoiceEndpoints
{
    /// <summary>POST /api/consent-choice: always 204, so the page learns nothing and never waits.</summary>
    public static IEndpointConventionBuilder MapConsentChoices(this IEndpointRouteBuilder app) =>
        app.MapPost(ConsentChoices.Path, async (HttpContext context, ConsentChoices choices) =>
        {
            await choices.RecordAsync(context);
            return Results.NoContent();
        }).AllowAnonymous();
}
