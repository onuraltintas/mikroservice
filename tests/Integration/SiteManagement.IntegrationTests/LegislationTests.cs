using System.Net;
using System.Text.Json;
using SiteManagement.Domain;

namespace SiteManagement.IntegrationTests;

/// <summary>21.12.2026: the read-only legislation (mevzuat) page: law texts every site member can read.</summary>
[Collection(SiteManagementCollection.Name)]
public sealed class LegislationTests(SiteManagementHost host)
{
    private async Task<(Guid Id, HttpClient Manager)> NewSiteAsync()
    {
        var manager = Guid.NewGuid();
        var id = await host.SetupAsync(manager, $"Mevzuat {Guid.NewGuid():N}"[..14], 2);
        return (id, host.Client(manager));
    }

    private async Task<HttpClient> MemberAsync(Guid propertyId, PropertyRole role)
    {
        var user = Guid.NewGuid();
        await using var db = host.NewDb();
        db.PropertyMemberships.Add(new PropertyMembership { Id = Guid.NewGuid(), PropertyId = propertyId, IdentityUserId = user, Role = role, IsActive = true, CreatedAtUtc = DateTimeOffset.UtcNow });
        await db.SaveChangesAsync();
        return host.Client(user);
    }

    private static string Url(Guid propertyId, string path = "") => $"/api/site-management/v1/properties/{propertyId}/legislation{path}";

    private static async Task<JsonElement> Json(HttpResponseMessage response)
    {
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, $"{(int)response.StatusCode}: {text}");
        return JsonDocument.Parse(text).RootElement.Clone();
    }

    [Fact]
    public async Task Every_member_lists_the_condominium_law()
    {
        var (id, manager) = await NewSiteAsync();
        var tenant = await MemberAsync(id, PropertyRole.ResidentTenant);

        foreach (var client in new[] { manager, tenant })
        {
            var list = await Json(await client.GetAsync(Url(id)));
            var law = list.EnumerateArray().Single(d => d.GetProperty("id").GetString() == "kmk-634");
            Assert.Equal("Kat Mülkiyeti Kanunu", law.GetProperty("title").GetString());
            Assert.Equal("law", law.GetProperty("kind").GetString());
            Assert.Equal("634", law.GetProperty("number").GetString());
            Assert.Equal(89, law.GetProperty("articleCount").GetInt32());
            Assert.Equal("2026-12-21", law.GetProperty("retrievedAt").GetString());
        }
    }

    [Fact]
    public async Task The_law_text_comes_in_sections_and_articles()
    {
        var (id, _) = await NewSiteAsync();
        var resident = await MemberAsync(id, PropertyRole.ResidentOwner);

        var law = await Json(await resident.GetAsync(Url(id, "/kmk-634")));
        Assert.StartsWith("https://www.mevzuat.gov.tr/", law.GetProperty("sourceUrl").GetString());
        var sections = law.GetProperty("sections").EnumerateArray().ToList();
        Assert.Equal("Birinci Bölüm · Genel Hükümler", sections[0].GetProperty("title").GetString());
        var articles = sections.SelectMany(s => s.GetProperty("articles").EnumerateArray()).ToList();
        Assert.Equal(89, articles.Count);
        Assert.Equal(articles.Count, articles.Select(a => a.GetProperty("key").GetString()).Distinct().Count());

        var vote = articles.Single(a => a.GetProperty("key").GetString() == "31");
        Assert.Equal("Madde 31", vote.GetProperty("label").GetString());
        Assert.Equal("III - Oya katılma", vote.GetProperty("heading").GetString());
        Assert.StartsWith("Her kat maliki, arsa payı oranına bakılmaksızın, bir tek oy hakkına sahiptir.",
            vote.GetProperty("paragraphs")[0].GetString());
        Assert.Contains(articles, a => a.GetProperty("key").GetString() == "ek-1");
        Assert.Contains(articles, a => a.GetProperty("key").GetString() == "gecici-1");
    }

    [Fact]
    public async Task Outsiders_and_unknown_documents_get_not_found()
    {
        var (id, manager) = await NewSiteAsync();

        Assert.Equal(HttpStatusCode.NotFound, (await host.Client(Guid.NewGuid()).GetAsync(Url(id))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await host.Client(Guid.NewGuid()).GetAsync(Url(id, "/kmk-634"))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await manager.GetAsync(Url(id, "/yok"))).StatusCode);
    }
}
