using System.Diagnostics.Metrics;
using System.Net;
using System.Text;
using EduPlatform.Gateway.Consent;
using EduPlatform.Gateway.RateLimiting;
using EduPlatform.Gateway.UnitTests.Infrastructure;

namespace EduPlatform.Gateway.UnitTests;

/// <summary>
/// The anonymous cookie-banner choice tally (18.12.2026): only small, fixed label sets are counted, nothing identifying.
/// </summary>
[Collection(GatewayCollection.Name)]
public sealed class ConsentChoiceTests
{
    private const string Phone = "Mozilla/5.0 (iPhone; CPU iPhone OS 18_0 like Mac OS X) AppleWebKit/605.1.15 Mobile/15E148";
    private readonly BackendFixture _fixture;

    public ConsentChoiceTests(BackendFixture fixture) => _fixture = fixture;

    [Theory]
    [InlineData("eduivme.com", "eduivme")]
    [InlineData("www.maxkoc.com", "maxkoc")]
    [InlineData("MasterHizliOkuma.com:443", "masterhizliokuma")]
    [InlineData("maxogren.eduivme.com", "maxogren")]
    [InlineData("onalsitetakip.com.", "onalsitetakip")]
    [InlineData("admin.eduivme.com", null)]
    [InlineData("localhost", null)]
    [InlineData(null, null)]
    public void Only_the_public_sites_are_counted(string? host, string? expected) =>
        Assert.Equal(expected, ConsentChoices.SiteOf(host));

    [Theory]
    [InlineData(Phone, "telefon")]
    [InlineData("Mozilla/5.0 (Linux; Android 14; Pixel 8) Chrome/131.0 Mobile Safari/537.36", "telefon")]
    [InlineData("Mozilla/5.0 (Linux; Android 14; SM-X710) Chrome/131.0 Safari/537.36", "tablet")]
    [InlineData("Mozilla/5.0 (iPad; CPU OS 18_0 like Mac OS X) AppleWebKit/605.1.15", "tablet")]
    [InlineData("Mozilla/5.0 (Windows NT 10.0; Win64; x64) Chrome/131.0 Safari/537.36", "bilgisayar")]
    [InlineData("Mozilla/5.0 (compatible; Googlebot/2.1; +http://www.google.com/bot.html)", null)]
    [InlineData("", null)]
    public void Device_type_comes_from_the_user_agent_and_crawlers_are_ignored(string agent, string? expected) =>
        Assert.Equal(expected, ConsentChoices.DeviceOf(agent));

    [Theory]
    [InlineData("www.google.com.tr", "google")]
    [InlineData("l.instagram.com", "instagram")]
    [InlineData("lm.facebook.com", "facebook")]
    [InlineData("t.co", "x")]
    [InlineData("yandex.com.tr", "yandex")]
    [InlineData("maxkoc.com", "site-ici")]
    [InlineData("", "dogrudan")]
    [InlineData(null, "dogrudan")]
    [InlineData("forum.example.org", "diger")]
    [InlineData("notinstagram.com", "diger")]
    public void Referrers_are_reduced_to_a_short_known_name(string? host, string expected) =>
        Assert.Equal(expected, ConsentChoices.SourceOf(host));

    [Fact]
    public void Pages_keep_only_a_bounded_set_of_first_segments()
    {
        using var choices = new ConsentChoices();
        Assert.Equal("anasayfa", choices.PageOf("eduivme", ""));
        Assert.Equal("yasal", choices.PageOf("eduivme", "/yasal/"));
        Assert.Equal(ConsentChoices.OtherPage, choices.PageOf("eduivme", "davet/abc?token=1"));
        for (var i = 0; i < ConsentChoices.MaxPagesPerSite; i++) choices.PageOf("eduivme", $"sayfa-{i}");
        Assert.Equal(ConsentChoices.OtherPage, choices.PageOf("eduivme", "yeni-bolum"));
        Assert.Equal("yasal", choices.PageOf("eduivme", "yasal"));
        Assert.Equal("yeni-bolum", choices.PageOf("maxkoc", "yeni-bolum"));
    }

    [Fact]
    public void Every_site_choice_device_and_source_starts_at_zero()
    {
        var counted = new List<string>();
        using var listener = Listen(counted);
        using var choices = new ConsentChoices();

        Assert.Equal(6 * 2 * 3, counted.Count(entry => entry.StartsWith("eduplatform.gateway.consent.choices ", StringComparison.Ordinal) && entry.EndsWith(" #0", StringComparison.Ordinal)));
        Assert.Contains("eduplatform.gateway.consent.choices site=onalsitetakip choice=ret device=tablet #0", counted);
        Assert.Contains("eduplatform.gateway.consent.sources site=maxogren choice=kabul source=instagram #0", counted);
        Assert.Contains("eduplatform.gateway.consent.sources site=eduivme choice=ret source=dogrudan #0", counted);
        Assert.Equal(1, counted.Count(entry => entry == "eduplatform.gateway.consent.sources site=eduivme choice=ret source=facebook #0"));
    }

    [Fact]
    public async Task The_gateway_starts_the_counters_at_zero_before_any_request()
    {
        var counted = new List<string>();
        using var listener = Listen(counted);
        await using var gateway = _fixture.CreateGateway();
        using var client = gateway.CreateClient();

        using var health = await client.GetAsync("/health");
        Assert.Contains("eduplatform.gateway.consent.choices site=eduivme choice=kabul device=telefon #0", counted);
    }

    [Fact]
    public async Task A_choice_is_counted_without_sign_in_and_answers_204()
    {
        var counted = new List<string>();
        using var listener = Listen(counted);
        await using var gateway = _fixture.CreateGateway();
        using var client = gateway.CreateClient();

        using var accepted = await Post(client, "maxkoc.com", """{"choice":"granted","page":"","source":"www.instagram.com"}""");
        using var foreign = await Post(client, "admin.eduivme.com", """{"choice":"denied","page":"","source":""}""");
        using var broken = await Post(client, "maxkoc.com", "not json");
        listener.RecordObservableInstruments();

        Assert.All(new[] { accepted, foreign, broken }, response => Assert.Equal(HttpStatusCode.NoContent, response.StatusCode));
        Assert.Contains("eduplatform.gateway.consent.choices site=maxkoc choice=kabul device=telefon", counted);
        Assert.Contains("eduplatform.gateway.consent.sources site=maxkoc choice=kabul source=instagram", counted);
        Assert.Contains("eduplatform.gateway.consent.pages site=maxkoc choice=kabul page=anasayfa", counted);
        Assert.DoesNotContain(counted, entry => entry.Contains("choice=ret") && !entry.EndsWith(" #0", StringComparison.Ordinal));
    }

    private static async Task<HttpResponseMessage> Post(HttpClient client, string host, string body)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, ConsentChoices.Path)
        {
            Content = new StringContent(body, Encoding.UTF8, "text/plain")
        };
        request.Headers.Host = host;
        request.Headers.UserAgent.ParseAdd(Phone);
        request.Headers.Add(GatewayFactory.TestRemoteIpHeader, GatewayFactory.RandomClientIp());
        return await client.SendAsync(request);
    }

    private static MeterListener Listen(List<string> counted)
    {
        var listener = new MeterListener
        {
            InstrumentPublished = (instrument, meterListener) =>
            {
                if (instrument.Meter.Name == GatewayMetrics.MeterName && instrument.Name.StartsWith("eduplatform.gateway.consent.", StringComparison.Ordinal))
                    meterListener.EnableMeasurementEvents(instrument);
            }
        };
        listener.SetMeasurementEventCallback<long>((instrument, value, tags, _) =>
        {
            var entry = instrument.Name + " " + string.Join(" ", tags.ToArray().Select(tag => $"{tag.Key}={tag.Value}"));
            lock (counted) counted.Add(value == 0 ? entry + " #0" : entry);
        });
        listener.Start();
        return listener;
    }
}
