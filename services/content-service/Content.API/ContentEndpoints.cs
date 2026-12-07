using System.Security.Claims;
using Content.Application;
using Content.Domain;

namespace Content.API;

public static class ContentPolicies
{
    /// <summary>
    /// F0: the system admin. Author and reviewer permissions come with F1, when the editors arrive (ADR-002).
    /// </summary>
    public const string Admin = "ContentAdmin";
}

/// <summary>The admin section "İçerik" (content studio): what the service knows, and the libraries.</summary>
public static class ContentEndpoints
{
    public const string Prefix = "/api/content/v1";

    public static void MapContentEndpoints(this WebApplication app)
    {
        var admin = app.MapGroup(Prefix).RequireAuthorization(ContentPolicies.Admin);

        admin.MapGet("/capabilities", () => Results.Ok(CapabilitiesResponse.Current));

        admin.MapGet("/libraries", (IContentLibraries libraries, CancellationToken cancellationToken) =>
            libraries.ListAsync(cancellationToken));
        admin.MapGet("/libraries/{id:guid}", async (Guid id, IContentLibraries libraries, CancellationToken cancellationToken) =>
            await libraries.GetAsync(id, cancellationToken) is { } library ? Results.Ok(library) : Results.NotFound());
        admin.MapPost("/libraries", async (CreateLibraryRequest request, IContentLibraries libraries, CancellationToken cancellationToken) =>
        {
            var library = await libraries.CreatePlatformAsync(request, cancellationToken);
            return Results.Created($"{Prefix}/libraries/{library.Id}", library);
        });

        // F1: content items and their numbered versions. Every change sends the revision the editor saw.
        admin.MapGet("/items", (Guid? libraryId, ContentType? type, ContentStatus? status, string? search, int? page, int? pageSize,
                IContentItems items, CancellationToken cancellationToken) =>
            items.ListAsync(new ContentItemQuery(libraryId, type, status, search, page ?? 1, pageSize ?? 50), cancellationToken));
        admin.MapGet("/items/{id:guid}", async (Guid id, IContentItems items, CancellationToken cancellationToken) =>
            await items.GetAsync(id, cancellationToken) is { } item ? Results.Ok(item) : Results.NotFound());
        admin.MapGet("/items/{id:guid}/versions/{versionNo:int}", async (Guid id, int versionNo, IContentItems items,
                CancellationToken cancellationToken) =>
            await items.GetVersionAsync(id, versionNo, cancellationToken) is { } version ? Results.Ok(version) : Results.NotFound());
        admin.MapPost("/items", async (CreateContentItemRequest request, ClaimsPrincipal user, IContentItems items,
            CancellationToken cancellationToken) =>
        {
            var item = await items.CreateAsync(request, UserId(user), cancellationToken);
            return Results.Created($"{Prefix}/items/{item.Id}", item);
        });
        admin.MapPut("/items/{id:guid}/draft", (Guid id, EditDraftRequest request, IContentItems items, CancellationToken cancellationToken) =>
            items.EditDraftAsync(id, request, cancellationToken));
        admin.MapPut("/items/{id:guid}/details", (Guid id, EditItemDetailsRequest request, IContentItems items,
                CancellationToken cancellationToken) =>
            items.EditDetailsAsync(id, request, cancellationToken));
        admin.MapPost("/items/{id:guid}/actions/{action}", async (Guid id, string action, ContentItemActionRequest request,
            ClaimsPrincipal user, IContentItems items, CancellationToken cancellationToken) =>
            Actions.TryGetValue(action, out var known)
                ? Results.Ok(await items.ActAsync(id, known, request, UserId(user), cancellationToken))
                : Results.NotFound());
    }

    /// <summary>The action names in the URL, kebab-case.</summary>
    public static readonly IReadOnlyDictionary<string, ContentItemAction> Actions = new Dictionary<string, ContentItemAction>(StringComparer.Ordinal)
    {
        ["submit"] = ContentItemAction.Submit,
        ["request-changes"] = ContentItemAction.RequestChanges,
        ["approve"] = ContentItemAction.Approve,
        ["publish"] = ContentItemAction.Publish,
        ["new-draft"] = ContentItemAction.NewDraft,
        ["retire"] = ContentItemAction.Retire
    };

    // The admin policy already requires a non-empty "sub".
    private static Guid UserId(ClaimsPrincipal user) => Guid.Parse(user.FindFirstValue("sub")!);
}
