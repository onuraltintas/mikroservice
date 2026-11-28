using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace SiteManagement.IntegrationTests;

/// <summary>28.11.2026: the public site's texts are edited in the admin panel and show at once.</summary>
[Collection(SiteManagementCollection.Name)]
public sealed class PublicContentTests(SiteManagementHost host)
{
    private const string Public = "/api/site-management/v1/public/content";
    private const string Admin = "/api/site-management/v1/admin/content";

    private static async Task<JsonNode> Json(HttpResponseMessage response)
    {
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, $"{(int)response.StatusCode}: {text}");
        return JsonNode.Parse(text)!;
    }

    [Fact]
    public async Task Every_section_has_its_built_in_text_until_the_admin_saves_one_and_then_shows_the_new_text_at_once()
    {
        var anonymous = host.Factory.CreateClient();
        var admin = host.Client(host.SystemAdmin, systemAdmin: true);
        await admin.PostAsync($"{Admin}/home.hero/reset", null);

        var first = await anonymous.GetAsync(Public);
        Assert.Equal("no-cache", first.Headers.CacheControl?.ToString());
        var etag = first.Headers.ETag!.Tag;
        var content = await Json(first);
        foreach (var key in new[] { "announcement", "home.hero", "home.features", "home.roles", "home.steps", "home.cta", "pricing", "contact", "footer", "seo",
                     "legal.kvkk", "legal.gizlilik", "legal.kullanim", "legal.cerez" })
            Assert.NotNull(content[key]);
        Assert.Equal(4, content["pricing"]!["tiers"]!.AsArray().Count);

        // Unchanged: a bodiless 304.
        var again = new HttpRequestMessage(HttpMethod.Get, Public);
        again.Headers.IfNoneMatch.ParseAdd(etag);
        Assert.Equal(HttpStatusCode.NotModified, (await anonymous.SendAsync(again)).StatusCode);

        var sections = (await Json(await admin.GetAsync(Admin))).AsArray();
        var hero = sections.First(s => s!["key"]!.GetValue<string>() == "home.hero")!;
        Assert.False(hero["isCustomized"]!.GetValue<bool>());
        var edited = hero["content"]!.DeepClone().AsObject();
        edited["titleStart"] = "Yeni başlık, ";
        Assert.Contains("Aidattan rapora", hero["defaultContent"]!.ToJsonString());
        var saved = await Json(await admin.PutAsJsonAsync($"{Admin}/home.hero", new { content = edited }));
        Assert.True(saved["isCustomized"]!.GetValue<bool>());

        var changed = new HttpRequestMessage(HttpMethod.Get, Public);
        changed.Headers.IfNoneMatch.ParseAdd(etag);
        var response = await anonymous.SendAsync(changed);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("Yeni başlık, ", (await Json(response))["home.hero"]!["titleStart"]!.GetValue<string>());

        await Json(await admin.PostAsync($"{Admin}/home.hero/reset", null));
        Assert.Equal("Aidattan rapora, ", (await Json(await anonymous.GetAsync(Public)))["home.hero"]!["titleStart"]!.GetValue<string>());
    }

    [Fact]
    public async Task Only_the_admin_edits_and_a_section_keeps_its_shape()
    {
        var manager = host.Client(Guid.NewGuid());
        Assert.Equal(HttpStatusCode.Forbidden, (await manager.PutAsJsonAsync($"{Admin}/footer", new { content = new { text = "x" } })).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await host.Factory.CreateClient().GetAsync(Admin)).StatusCode);

        var admin = host.Client(host.SystemAdmin, systemAdmin: true);
        Assert.Equal(HttpStatusCode.NotFound, (await admin.PutAsJsonAsync($"{Admin}/nope", new { content = new { text = "x" } })).StatusCode);

        async Task Rejected(string key, object content)
        {
            var r = await admin.PutAsJsonAsync($"{Admin}/{key}", new { content });
            Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
            var body = JsonNode.Parse(await r.Content.ReadAsStringAsync())!;
            Assert.Equal("Content.Invalid", body["code"]!.GetValue<string>());
        }

        await Rejected("footer", new { text = "x", extra = 1 });                       // unknown field
        await Rejected("footer", new { text = 5 });                                    // wrong kind
        await Rejected("footer", new { text = new string('x', 5001) });                // too long
        await Rejected("pricing", new { tiers = new[] { new { name = "A", price = 1 } } }); // unknown field in a list item
        await Rejected("announcement", new { enabled = true, text = "Bakım", linkUrl = "javascript:alert(1)" });
        await Rejected("announcement", new { enabled = true, text = " " });
        await Rejected("seo", new { home = new { title = new string('t', 121) } });

        // A partial section is fine: the site fills the rest from its built-in text.
        await Json(await admin.PutAsJsonAsync($"{Admin}/announcement", new { content = new { enabled = true, text = "Bakım 23:00'te", linkUrl = "/iletisim" } }));
        var band = (await Json(await host.Factory.CreateClient().GetAsync(Public)))["announcement"]!;
        Assert.True(band["enabled"]!.GetValue<bool>());
        await Json(await admin.PostAsync($"{Admin}/announcement/reset", null));
    }

    [Fact]
    public async Task The_company_details_are_not_kept_for_minutes_either()
    {
        var response = await host.Factory.CreateClient().GetAsync("/api/site-management/v1/public/company");
        Assert.Equal("no-cache", response.Headers.CacheControl?.ToString());
        Assert.NotNull(response.Headers.ETag);
    }
}
