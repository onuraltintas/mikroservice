using Microsoft.AspNetCore.Mvc;
using Site.Infrastructure;

namespace Site.API;

public sealed record NewsletterTokenRequest(string? Token);
public sealed record AnsweredRequest(bool Answered);

public static class SitePolicies
{
    public const string Admin = "SiteAdmin";
}

/// <summary>
/// eduivme.com and maxkampus.com: what visitors read (/api/site, no sign-in) and what the admin edits (/api/site-admin, system admin).
/// </summary>
public static class SiteEndpoints
{
    public static void MapSiteEndpoints(this WebApplication app)
    {
        var site = app.MapGroup("/api/site").AllowAnonymous().AddEndpointFilter(Refusals);
        site.MapGet("/home", async (HttpContext http, SiteContent content, CancellationToken cancellationToken) =>
        {
            Cache(http, 60);
            return Results.Ok(await content.GetHomeAsync(cancellationToken));
        });
        site.MapGet("/pages/{slug}", async (string slug, HttpContext http, SiteContent content, CancellationToken cancellationToken) =>
        {
            Cache(http, 60);
            return await content.GetPageAsync(slug, cancellationToken) is { } page ? Results.Ok(page) : Results.NotFound();
        });
        site.MapGet("/sitemap", async (HttpContext http, SiteContent content, CancellationToken cancellationToken) =>
        {
            Cache(http, 300);
            return Results.Ok(await content.GetSitemapAsync(cancellationToken));
        });
        site.MapGet("/media/{id:guid}", async (Guid id, HttpContext http, SiteContent content, CancellationToken cancellationToken) =>
        {
            var file = await content.GetMediaFileAsync(id, cancellationToken);
            if (file is null) return Results.NotFound();
            // An uploaded image never changes under its id.
            http.Response.Headers.CacheControl = "public, max-age=31536000, immutable";
            http.Response.Headers.XContentTypeOptions = "nosniff";
            http.Response.Headers.ContentSecurityPolicy = "default-src 'none'; sandbox";
            return Results.File(file.Content, file.ContentType, enableRangeProcessing: false, entityTag: new Microsoft.Net.Http.Headers.EntityTagHeaderValue($"\"{file.Sha256}\""));
        });

        // maxogren.eduivme.com (11.12.2026): only a home page; the literal address wins over /sites/{siteKey} below.
        site.MapGet("/sites/maxogren/home", async (HttpContext http, SiteContent content, CancellationToken cancellationToken) =>
        {
            Cache(http, 60);
            return Results.Ok(await content.GetMaxogrenHomeAsync(cancellationToken));
        });

        // maxkampus.com (19.11.2026). The site name is part of the address so a third site needs no new routes.
        var sites = site.MapGroup("/sites/{siteKey}").AddEndpointFilter(KnownSite);
        sites.MapGet("/home", async (string siteKey, HttpContext http, SiteContent content, CancellationToken cancellationToken) =>
        {
            Cache(http, 60);
            return Results.Ok(await content.GetMaxkampusHomeAsync(cancellationToken));
        });
        sites.MapGet("/pages/{slug}", async (string siteKey, string slug, HttpContext http, SiteContent content, CancellationToken cancellationToken) =>
        {
            Cache(http, 60);
            return await content.GetMaxkampusPageAsync(slug, cancellationToken) is { } page ? Results.Ok(page) : Results.NotFound();
        });
        sites.MapGet("/posts", async (string siteKey, string? category, int? skip, int? take, HttpContext http, SiteContent content, CancellationToken cancellationToken) =>
        {
            Cache(http, 60);
            return Results.Ok(await content.GetPostsAsync(category, skip ?? 0, take ?? 12, cancellationToken));
        });
        sites.MapGet("/posts/{slug}", async (string siteKey, string slug, HttpContext http, SiteContent content, CancellationToken cancellationToken) =>
        {
            Cache(http, 60);
            return await content.GetPostAsync(slug, cancellationToken) is { } post ? Results.Ok(post) : Results.NotFound();
        });
        sites.MapGet("/notices", async (string siteKey, string? audience, HttpContext http, SiteContent content, CancellationToken cancellationToken) =>
        {
            Cache(http, 60);
            return Results.Ok(await content.GetNoticesAsync(audience, cancellationToken));
        });
        sites.MapGet("/sitemap", async (string siteKey, HttpContext http, SiteContent content, CancellationToken cancellationToken) =>
        {
            Cache(http, 300);
            return Results.Ok(await content.GetMaxkampusSitemapAsync(cancellationToken));
        });
        // maxkampus.com/sitemap.xml (Caddy rewrites it here): the fixed pages, content pages and blog posts.
        sites.MapGet("/sitemap.xml", async (string siteKey, HttpContext http, SiteContent content, IConfiguration configuration, CancellationToken cancellationToken) =>
        {
            Cache(http, 3600);
            var origin = (configuration["Site:MaxkampusPublicUrl"] ?? "https://maxkampus.com").TrimEnd('/');
            var items = await content.GetMaxkampusSitemapAsync(cancellationToken);
            var fixedPages = new[] { "/", "/fiyatlar", "/blog", "/iletisim", "/yasal/privacy", "/yasal/kvkk", "/yasal/cookies", "/yasal/course-management-terms" };
            var builder = new System.Text.StringBuilder("<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n<urlset xmlns=\"http://www.sitemaps.org/schemas/sitemap/0.9\">\n");
            foreach (var path in fixedPages) builder.Append($"  <url><loc>{System.Security.SecurityElement.Escape(origin + path)}</loc></url>\n");
            // The contact and pricing pages are kept as entries for their text; their address is the fixed one above.
            foreach (var item in items.Where(item => item.Path is not ("/sayfa/iletisim" or "/sayfa/fiyatlar")))
                builder.Append($"  <url><loc>{System.Security.SecurityElement.Escape(origin + item.Path)}</loc><lastmod>{item.LastModified:yyyy-MM-dd}</lastmod></url>\n");
            builder.Append("</urlset>\n");
            return Results.Text(builder.ToString(), "application/xml; charset=utf-8");
        });
        // The four sites' forms (28.11.2026): eduivme.com, maxkampus.com, maxkoc.com and masterhizliokuma.com.
        var forms = site.MapGroup("/sites/{siteKey}").AddEndpointFilter(FormSite);
        forms.MapPost("/contact", async (string siteKey, ContactRequest request, SiteForms service, CancellationToken cancellationToken) =>
        {
            await service.SendContactAsync(siteKey, request, cancellationToken);
            return Results.Accepted();
        });
        // 29.11.2026: the e-mail, phone, address, working hours and map link the contact page shows (shared row + the site's own).
        forms.MapGet("/contact-details", async (string siteKey, HttpContext http, SiteContactDetailsService service, CancellationToken cancellationToken) =>
        {
            Cache(http, 60);
            return Results.Ok(await service.GetShownAsync(siteKey, cancellationToken));
        });
        // Which privacy policy and consent text the form shows (their versions are sent back with the subscription).
        forms.MapGet("/newsletter/terms", async (string siteKey, HttpContext http, SiteForms service, CancellationToken cancellationToken) =>
        {
            http.Response.Headers.CacheControl = "no-store";
            return Results.Ok(await service.GetTermsAsync(siteKey, cancellationToken));
        });
        forms.MapPost("/newsletter", async (string siteKey, SubscribeRequest request, SiteForms service, CancellationToken cancellationToken) =>
        {
            await service.SubscribeAsync(siteKey, request, cancellationToken);
            return Results.Accepted();
        });
        forms.MapPost("/newsletter/confirm", async (string siteKey, NewsletterTokenRequest request, SiteForms service, CancellationToken cancellationToken) =>
            await service.ConfirmAsync(siteKey, request.Token, cancellationToken) ? Results.NoContent()
                : Results.Problem(detail: "Bu onay bağlantısı geçersiz ya da süresi dolmuş. Bülten formundan yeniden abone olabilirsiniz.", statusCode: 404));
        forms.MapPost("/newsletter/unsubscribe", async (string siteKey, NewsletterTokenRequest request, SiteForms service, CancellationToken cancellationToken) =>
            await service.UnsubscribeAsync(siteKey, request.Token, cancellationToken) ? Results.NoContent()
                : Results.Problem(detail: "Bu bağlantı geçersiz. Bültenden ayrılmak için bize iletişim formundan yazabilirsiniz.", statusCode: 404));

        var admin = app.MapGroup("/api/site-admin").RequireAuthorization(SitePolicies.Admin).AddEndpointFilter(Refusals);
        admin.MapGet("/entries", (string? group, string? site, SiteContent content, CancellationToken cancellationToken) =>
            content.GetEntriesAsync(group, cancellationToken, site));
        admin.MapGet("/entries/{id:guid}", async (Guid id, SiteContent content, CancellationToken cancellationToken) =>
            await content.GetEntryAsync(id, cancellationToken) is { } entry ? Results.Ok(entry) : Results.NotFound());
        admin.MapPost("/entries", async (SiteEntryRequest request, SiteContent content, CancellationToken cancellationToken) =>
            Results.Ok(await content.CreateAsync(request, cancellationToken)));
        admin.MapPut("/entries/{id:guid}", async (Guid id, SiteEntryRequest request, SiteContent content, CancellationToken cancellationToken) =>
            Results.Ok(await content.UpdateAsync(id, request, cancellationToken)));
        admin.MapDelete("/entries/{id:guid}", async (Guid id, SiteContent content, CancellationToken cancellationToken) =>
            await content.DeleteAsync(id, cancellationToken) ? Results.NoContent() : Results.NotFound());
        admin.MapPut("/entries/order", async (SiteOrderRequest request, SiteContent content, CancellationToken cancellationToken) =>
        {
            await content.ReorderAsync(request, cancellationToken);
            return Results.NoContent();
        });
        admin.MapGet("/entries/{id:guid}/revisions", (Guid id, SiteContent content, CancellationToken cancellationToken) =>
            content.GetRevisionsAsync(id, cancellationToken));
        admin.MapPost("/entries/{id:guid}/revisions/{revisionId:guid}/restore", async (Guid id, Guid revisionId, SiteContent content, CancellationToken cancellationToken) =>
            Results.Ok(await content.RestoreAsync(id, revisionId, cancellationToken)));

        admin.MapGet("/media", (SiteContent content, CancellationToken cancellationToken) => content.GetMediaAsync(cancellationToken));
        admin.MapPost("/media", async (IFormFile? file, [FromForm] string? altText, SiteContent content, CancellationToken cancellationToken) =>
        {
            if (file is null) throw new SiteRequestException(400, "Bir görsel seçin.", new Dictionary<string, string[]> { ["file"] = ["Bir görsel seçin."] });
            if (file.Length > SiteRules.MaxMediaBytes)
                throw new SiteRequestException(400, "Görsel en çok 2 MB olabilir.", new Dictionary<string, string[]> { ["file"] = ["Görsel en çok 2 MB olabilir."] });
            using var buffer = new MemoryStream();
            await file.CopyToAsync(buffer, cancellationToken);
            return Results.Ok(await content.UploadMediaAsync(file.FileName, buffer.ToArray(), altText, cancellationToken));
        }).DisableAntiforgery();
        admin.MapDelete("/media/{id:guid}", async (Guid id, SiteContent content, CancellationToken cancellationToken) =>
            await content.DeleteMediaAsync(id, cancellationToken) ? Results.NoContent() : Results.NotFound());

        // The contact details: "shared" for all four sites, or one site's own fields (29.11.2026).
        admin.MapGet("/contact-details", (SiteContactDetailsService service, CancellationToken cancellationToken) =>
            service.GetAdminAsync(cancellationToken));
        admin.MapPut("/contact-details/{key}", async (string key, ContactDetailsRequest request, HttpContext http, SiteContactDetailsService service,
            CancellationToken cancellationToken) => Results.Ok(await service.SaveAsync(key, AdminId(http), request, cancellationToken)));

        var inbox = admin.MapGroup("/sites/{siteKey}").AddEndpointFilter(FormSite);
        inbox.MapGet("/messages", (string siteKey, string? status, string? q, int? skip, int? take, SiteForms service, CancellationToken cancellationToken) =>
            service.GetMessagesAsync(siteKey, status, q, skip ?? 0, take ?? 50, cancellationToken));
        inbox.MapPut("/messages/{id:guid}/answered", async (string siteKey, Guid id, AnsweredRequest request, HttpContext http, SiteForms service, CancellationToken cancellationToken) =>
            await service.MarkAnsweredAsync(siteKey, id, AdminId(http), request.Answered, cancellationToken) ? Results.NoContent() : Results.NotFound());
        inbox.MapPost("/messages/{id:guid}/reply", async (string siteKey, Guid id, ReplyRequest request, HttpContext http, SiteForms service, CancellationToken cancellationToken) =>
            await service.ReplyAsync(siteKey, id, AdminId(http), request, cancellationToken) is { } message ? Results.Ok(message) : Results.NotFound());
        inbox.MapDelete("/messages/{id:guid}", async (string siteKey, Guid id, SiteForms service, CancellationToken cancellationToken) =>
            await service.DeleteMessageAsync(siteKey, id, cancellationToken) ? Results.NoContent() : Results.NotFound());
        inbox.MapGet("/subscribers", (string siteKey, string? status, string? q, int? skip, int? take, SiteForms service, CancellationToken cancellationToken) =>
            service.GetSubscribersAsync(siteKey, status, q, skip ?? 0, take ?? 100, cancellationToken));
        inbox.MapGet("/subscribers.csv", async (string siteKey, HttpContext http, SiteForms service, CancellationToken cancellationToken) =>
        {
            http.Response.Headers.CacheControl = "no-store";
            return Results.File(System.Text.Encoding.UTF8.GetBytes(await service.ExportConfirmedCsvAsync(siteKey, cancellationToken)),
                "text/csv; charset=utf-8", $"{siteKey}-bulten-aboneleri.csv");
        });
        inbox.MapDelete("/subscribers/{id:guid}", async (string siteKey, Guid id, SiteForms service, CancellationToken cancellationToken) =>
            await service.DeleteSubscriberAsync(siteKey, id, cancellationToken) ? Results.NoContent() : Results.NotFound());
        inbox.MapGet("/campaigns", (string siteKey, SiteForms service, CancellationToken cancellationToken) =>
            service.GetCampaignsAsync(siteKey, cancellationToken));
        inbox.MapGet("/campaigns/{id:guid}", async (string siteKey, Guid id, SiteForms service, CancellationToken cancellationToken) =>
            await service.GetCampaignAsync(siteKey, id, cancellationToken) is { } campaign ? Results.Ok(campaign) : Results.NotFound());
        inbox.MapPost("/campaigns", async (string siteKey, CampaignRequest request, HttpContext http, SiteForms service, CancellationToken cancellationToken) =>
            Results.Ok(await service.CreateCampaignAsync(siteKey, AdminId(http), request, cancellationToken)));
        inbox.MapPut("/campaigns/{id:guid}", async (string siteKey, Guid id, CampaignRequest request, SiteForms service, CancellationToken cancellationToken) =>
            await service.UpdateCampaignAsync(siteKey, id, request, cancellationToken) is { } campaign ? Results.Ok(campaign) : Results.NotFound());
        inbox.MapDelete("/campaigns/{id:guid}", async (string siteKey, Guid id, SiteForms service, CancellationToken cancellationToken) =>
            await service.DeleteCampaignAsync(siteKey, id, cancellationToken) ? Results.NoContent() : Results.NotFound());
        inbox.MapPost("/campaigns/{id:guid}/test", async (string siteKey, Guid id, HttpContext http, SiteForms service, CancellationToken cancellationToken) =>
            await service.SendTestAsync(siteKey, id, AdminEmail(http), cancellationToken) ? Results.NoContent() : Results.NotFound());
        inbox.MapPost("/campaigns/{id:guid}/send", async (string siteKey, Guid id, HttpContext http, SiteForms service, CancellationToken cancellationToken) =>
            await service.StartSendingAsync(siteKey, id, AdminId(http), cancellationToken) is { } campaign ? Results.Ok(campaign) : Results.NotFound());
    }

    private static Guid AdminId(HttpContext http) =>
        Guid.TryParse(http.User.FindFirst("sub")?.Value, out var id) ? id : Guid.Empty;

    private static string? AdminEmail(HttpContext http) =>
        http.User.FindFirst("email")?.Value ?? http.User.FindFirst(System.Security.Claims.ClaimTypes.Email)?.Value;

    /// <summary>The four sites with a contact form and a newsletter.</summary>
    private static async ValueTask<object?> FormSite(EndpointFilterInvocationContext context, EndpointFilterDelegate next) =>
        context.HttpContext.Request.RouteValues["siteKey"] is string key && SiteRules.FormSites.Contains(key) ? await next(context) : Results.NotFound();

    /// <summary>Only maxkampus.com has these routes; eduivme.com keeps its own (above).</summary>
    private static async ValueTask<object?> KnownSite(EndpointFilterInvocationContext context, EndpointFilterDelegate next) =>
        context.HttpContext.Request.RouteValues["siteKey"] as string == SiteRules.Maxkampus ? await next(context) : Results.NotFound();

    private static async ValueTask<object?> Refusals(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        try
        {
            return await next(context);
        }
        catch (SiteRequestException refusal)
        {
            return refusal.Errors.Count > 0
                ? Results.ValidationProblem(refusal.Errors, detail: refusal.Message, statusCode: refusal.Status)
                : Results.Problem(detail: refusal.Message, statusCode: refusal.Status);
        }
    }

    private static void Cache(HttpContext http, int seconds) =>
        http.Response.Headers.CacheControl = $"public, max-age={seconds}";
}
