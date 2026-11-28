using System.Security.Claims;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using SiteManagement.Domain;
using SiteManagement.Infrastructure;

namespace SiteManagement.API;

/// <summary>
/// 28.11.2026: every text of onalsitetakip.com (home page, prices, contact, footer, announcement band, search titles,
/// legal texts) is edited in the admin panel. A section the admin never saved, or reset, shows the built-in text, which is
/// the same file the site carries for prerendering, so the site is never empty. A saved section must keep the shape of
/// the built-in one (same fields and kinds), so a typo cannot break a page.
/// </summary>
public static class PublicContentEndpoints
{
    public sealed record AdminContentSection(string Key, string Group, string Label, bool IsCustomized, DateTimeOffset? UpdatedAtUtc,
        JsonNode Content, JsonNode DefaultContent);

    public sealed record SaveContentRequest(JsonElement Content);

    private static readonly Lazy<JsonObject> Defaults = new(() =>
    {
        using var stream = typeof(PublicContentEndpoints).Assembly.GetManifestResourceStream("public-content.defaults.json")
            ?? throw new InvalidOperationException("public-content.defaults.json is not embedded.");
        return (JsonNode.Parse(stream) as JsonObject) ?? throw new InvalidOperationException("public-content.defaults.json is not an object.");
    });

    /// <summary>Admin menu order and names.</summary>
    private static readonly (string Key, string Group, string Label)[] Sections =
    [
        ("announcement", "Genel", "Üst duyuru bandı"),
        ("home.hero", "Ana sayfa", "Vitrin"),
        ("home.features", "Ana sayfa", "Özellik kartları"),
        ("home.roles", "Ana sayfa", "Kimler için"),
        ("home.steps", "Ana sayfa", "Adımlar"),
        ("home.cta", "Ana sayfa", "Kapanış çağrısı"),
        ("pricing", "Fiyatlar", "Fiyat sayfası"),
        ("contact", "İletişim", "İletişim sayfası"),
        ("footer", "Genel", "Alt bilgi"),
        ("seo", "Genel", "Arama motoru başlık ve açıklamaları"),
        ("legal.kvkk", "Yasal metinler", "KVKK aydınlatma metni"),
        ("legal.gizlilik", "Yasal metinler", "Gizlilik politikası"),
        ("legal.kullanim", "Yasal metinler", "Kullanım koşulları"),
        ("legal.cerez", "Yasal metinler", "Çerez politikası")
    ];

    public const int MaxBytes = 64 * 1024;
    public const int MaxString = 5000;
    public const int MaxItems = 60;

    public static void MapPublicContentEndpoints(this WebApplication app)
    {
        app.MapGet("/api/site-management/v1/public/content", async (SiteManagementDbContext db, HttpContext http, CancellationToken ct) =>
        {
            var saved = await LoadSavedAsync(db, ct);
            var result = new JsonObject();
            foreach (var (key, _, _) in Sections)
                result[key] = (saved.TryGetValue(key, out var row) ? row.Content : Defaults.Value[key])!.DeepClone();
            return PublicCache.Json(http, result);
        }).AllowAnonymous();

        var admin = app.MapGroup("/api/site-management/v1/admin/content").RequireAuthorization("SiteManagementAdmin");

        admin.MapGet("", async (SiteManagementDbContext db, CancellationToken ct) =>
        {
            var saved = await LoadSavedAsync(db, ct);
            return Results.Ok(Sections.Select(s =>
            {
                var has = saved.TryGetValue(s.Key, out var row);
                var fallback = Defaults.Value[s.Key]!;
                return new AdminContentSection(s.Key, s.Group, s.Label, has, has ? row.UpdatedAtUtc : null,
                    (has ? row.Content : fallback).DeepClone(), fallback.DeepClone());
            }));
        });

        admin.MapPut("/{key}", async (string key, SaveContentRequest request, ClaimsPrincipal user, SiteManagementDbContext db, TimeProvider time, CancellationToken ct) =>
        {
            var section = Sections.FirstOrDefault(s => s.Key == key);
            if (section.Key is null) return Results.NotFound();
            var problem = Validate(key, request.Content, out var content);
            if (problem is not null) return Results.BadRequest(new { code = "Content.Invalid", message = problem });

            var now = time.GetUtcNow();
            var row = await db.CmsPageContents.FirstOrDefaultAsync(x => x.SectionKey == key, ct);
            if (row is null)
            {
                row = new CmsPageContent { Id = Guid.NewGuid(), SectionKey = key };
                db.CmsPageContents.Add(row);
            }
            row.Title = section.Label;
            row.Subtitle = section.Group;
            row.PayloadJson = content!.ToJsonString();
            row.IsPublished = true;
            row.UpdatedAtUtc = now;
            db.AuditLogEntries.Add(new AuditLogEntry
            {
                Id = Guid.NewGuid(), ActorUserId = UserId(user), Action = "PublicContentSaved",
                EntityType = nameof(CmsPageContent), EntityId = key, CreatedAtUtc = now
            });
            await db.SaveChangesAsync(ct);
            return Results.Ok(new AdminContentSection(key, section.Group, section.Label, true, now, content.DeepClone(), Defaults.Value[key]!.DeepClone()));
        });

        // Back to the built-in text: the saved copy goes.
        admin.MapPost("/{key}/reset", async (string key, ClaimsPrincipal user, SiteManagementDbContext db, TimeProvider time, CancellationToken ct) =>
        {
            var section = Sections.FirstOrDefault(s => s.Key == key);
            if (section.Key is null) return Results.NotFound();
            var row = await db.CmsPageContents.FirstOrDefaultAsync(x => x.SectionKey == key, ct);
            if (row is not null)
            {
                db.CmsPageContents.Remove(row);
                db.AuditLogEntries.Add(new AuditLogEntry
                {
                    Id = Guid.NewGuid(), ActorUserId = UserId(user), Action = "PublicContentReset",
                    EntityType = nameof(CmsPageContent), EntityId = key, CreatedAtUtc = time.GetUtcNow()
                });
                await db.SaveChangesAsync(ct);
            }
            var fallback = Defaults.Value[key]!;
            return Results.Ok(new AdminContentSection(key, section.Group, section.Label, false, null, fallback.DeepClone(), fallback.DeepClone()));
        });
    }

    private static async Task<Dictionary<string, (JsonNode Content, DateTimeOffset UpdatedAtUtc)>> LoadSavedAsync(SiteManagementDbContext db, CancellationToken ct)
    {
        var keys = Sections.Select(s => s.Key).ToArray();
        var rows = await db.CmsPageContents.AsNoTracking().Where(x => keys.Contains(x.SectionKey) && x.IsPublished).ToListAsync(ct);
        var result = new Dictionary<string, (JsonNode, DateTimeOffset)>();
        foreach (var row in rows)
        {
            JsonNode? node;
            try { node = JsonNode.Parse(row.PayloadJson); } catch (JsonException) { continue; }
            // A row written before this shape check (or by hand) that no longer fits is ignored: the built-in text shows.
            if (node is JsonObject obj && Conforms(obj, Defaults.Value[row.SectionKey]!, 0) is null) result[row.SectionKey] = (obj, row.UpdatedAtUtc);
        }
        return result;
    }

    /// <summary>Null when the content can be saved; otherwise a message for the admin.</summary>
    public static string? Validate(string key, JsonElement content, out JsonObject? parsed)
    {
        parsed = null;
        if (content.ValueKind != JsonValueKind.Object) return "İçerik bir nesne olmalıdır.";
        var text = content.GetRawText();
        if (System.Text.Encoding.UTF8.GetByteCount(text) > MaxBytes) return "İçerik çok uzun (en çok 64 KB).";
        parsed = JsonNode.Parse(text)!.AsObject();
        var problem = Conforms(parsed, Defaults.Value[key]!, 0);
        if (problem is not null) return problem;

        if (key == "announcement")
        {
            var url = parsed["linkUrl"]?.GetValue<string>()?.Trim() ?? "";
            if (url.Length > 0 && !(url.StartsWith('/') && !url.StartsWith("//")) && !url.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                return "Duyuru bağlantısı / ile (site içi) ya da https:// ile başlamalıdır.";
            if (parsed["enabled"]?.GetValue<bool>() == true && string.IsNullOrWhiteSpace(parsed["text"]?.GetValue<string>()))
                return "Duyuru bandı açıkken metni boş olamaz.";
        }
        if (key == "seo")
            foreach (var page in parsed)
                if (page.Value is JsonObject p && ((p["title"]?.GetValue<string>().Length ?? 0) > 120 || (p["description"]?.GetValue<string>().Length ?? 0) > 320))
                    return "Arama motoru başlığı en çok 120, açıklaması en çok 320 karakter olabilir.";
        return null;
    }

    /// <summary>The value has the template's shape: same kinds, no unknown fields; list items follow the template's first item.</summary>
    private static string? Conforms(JsonNode? value, JsonNode template, int depth)
    {
        if (depth > 6) return "İçerik çok derin.";
        switch (template)
        {
            case JsonObject t:
                if (value is not JsonObject o) return "İçeriğin biçimi geçerli değil.";
                foreach (var (name, child) in o)
                {
                    if (!t.TryGetPropertyValue(name, out var childTemplate) || childTemplate is null) return $"Bilinmeyen alan: {name}.";
                    var problem = Conforms(child, childTemplate, depth + 1);
                    if (problem is not null) return problem;
                }
                return null;
            case JsonArray t:
                if (value is not JsonArray a) return "İçeriğin biçimi geçerli değil.";
                if (a.Count > MaxItems) return $"Bir listede en çok {MaxItems} öğe olabilir.";
                if (t.Count == 0) return a.Count == 0 ? null : "Bu liste boş kalmalıdır.";
                foreach (var item in a)
                {
                    var problem = Conforms(item, t[0]!, depth + 1);
                    if (problem is not null) return problem;
                }
                return null;
            default:
                if (value is not JsonValue v) return "İçeriğin biçimi geçerli değil.";
                var kind = template.GetValueKind();
                var bothBool = kind is JsonValueKind.True or JsonValueKind.False;
                bothBool = bothBool && v.GetValueKind() is JsonValueKind.True or JsonValueKind.False;
                if (v.GetValueKind() != kind && !bothBool)
                    return "İçeriğin biçimi geçerli değil.";
                if (kind == JsonValueKind.String && v.GetValue<string>().Length > MaxString) return $"Bir metin en çok {MaxString} karakter olabilir.";
                return null;
        }
    }

    private static Guid UserId(ClaimsPrincipal user) => Guid.TryParse(user.FindFirstValue("sub"), out var id) ? id : Guid.Empty;
}
