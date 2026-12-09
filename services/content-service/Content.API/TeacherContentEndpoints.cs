using System.Security.Claims;
using Content.Application;
using Content.Domain;
using Content.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace Content.API;

/// <summary>
/// ADR-004 L4.1 (decision 8): a teacher's own library. The teacher writes, publishes without review and may offer an item
/// to the platform's editors. Every call works only on the caller's library; another library's item answers 404.
/// Uploads (pictures, video) stay in the studio for now, so a teacher library holds text and question items only.
/// </summary>
public static class TeacherContentEndpoints
{
    public const string TeachPermission = "Permissions.Learning.Teach";
    /// <summary>A teacher library holds at most this many items (the storage limit of the first release).</summary>
    public const int MaxItems = 500;

    private static readonly IReadOnlyDictionary<string, ContentItemAction> Actions = new Dictionary<string, ContentItemAction>(StringComparer.Ordinal)
    {
        ["publish"] = ContentItemAction.PublishOwn,
        ["new-draft"] = ContentItemAction.NewDraft,
        ["retire"] = ContentItemAction.Retire,
        ["suggest"] = ContentItemAction.Suggest
    };

    public static void MapTeacherContentEndpoints(this WebApplication app)
    {
        var teacher = app.MapGroup(ContentEndpoints.Prefix + "/teacher").RequireAuthorization(ContentPolicies.Teacher)
            .AddEndpointFilter(ContentEndpoints.BodyIssuesFilter);

        teacher.MapGet("/library", async (ClaimsPrincipal user, ContentDbContext db, TimeProvider clock, CancellationToken cancellationToken) =>
        {
            var library = await LibraryAsync(db, UserId(user), clock, cancellationToken);
            var count = await db.Items.CountAsync(item => item.LibraryId == library.Id, cancellationToken);
            return Results.Ok(new { library = LibraryResponse.From(library), items = count, maxItems = MaxItems });
        });
        teacher.MapGet("/items", async (ContentType? type, ContentStatus? status, string? search, Guid? topicId, int? page, ClaimsPrincipal user,
            ContentDbContext db, TimeProvider clock, IContentItems items, CancellationToken cancellationToken) =>
        {
            var library = await LibraryAsync(db, UserId(user), clock, cancellationToken);
            return Results.Ok(await items.ListAsync(new ContentItemQuery(library.Id, type, status, search, TopicId: topicId, Page: page ?? 1), cancellationToken));
        });
        teacher.MapGet("/items/{id:guid}", async (Guid id, ClaimsPrincipal user, ContentDbContext db, IContentItems items, CancellationToken cancellationToken) =>
            await OwnsAsync(db, UserId(user), id, cancellationToken) && await items.GetAsync(id, cancellationToken) is { } item ? Results.Ok(item) : Results.NotFound());
        teacher.MapGet("/items/{id:guid}/preview", async (Guid id, int? versionNo, ClaimsPrincipal user, ContentDbContext db, IContentItems items,
                CancellationToken cancellationToken) =>
            await OwnsAsync(db, UserId(user), id, cancellationToken) && await items.PreviewAsync(id, versionNo, true, cancellationToken) is { } preview
                ? Results.Ok(preview) : Results.NotFound());
        teacher.MapPost("/items", async (CreateContentItemRequest request, ClaimsPrincipal user, ContentDbContext db, TimeProvider clock,
            IContentItems items, CancellationToken cancellationToken) =>
        {
            var library = await LibraryAsync(db, UserId(user), clock, cancellationToken);
            if (await db.Items.CountAsync(item => item.LibraryId == library.Id, cancellationToken) >= MaxItems)
                return Results.Json(new { success = false, code = "Content.LibraryFull",
                    message = $"Kütüphanende en çok {MaxItems} içerik olabilir. Kullanmadıklarını emekliye ayırıp yer açabilirsin." },
                    statusCode: StatusCodes.Status400BadRequest);
            var item = await items.CreateAsync(request with { LibraryId = library.Id }, UserId(user), cancellationToken);
            return Results.Created($"{ContentEndpoints.Prefix}/teacher/items/{item.Id}", item);
        });
        teacher.MapPut("/items/{id:guid}/draft", async (Guid id, EditDraftRequest request, ClaimsPrincipal user, ContentDbContext db,
                IContentItems items, CancellationToken cancellationToken) =>
            await OwnsAsync(db, UserId(user), id, cancellationToken) ? Results.Ok(await items.EditDraftAsync(id, request, UserId(user), cancellationToken)) : Results.NotFound());
        teacher.MapPut("/items/{id:guid}/details", async (Guid id, EditItemDetailsRequest request, ClaimsPrincipal user, ContentDbContext db,
                IContentItems items, CancellationToken cancellationToken) =>
            await OwnsAsync(db, UserId(user), id, cancellationToken) ? Results.Ok(await items.EditDetailsAsync(id, request, cancellationToken)) : Results.NotFound());
        teacher.MapPut("/items/{id:guid}/classification", async (Guid id, ClassifyItemRequest request, ClaimsPrincipal user, ContentDbContext db,
                IContentItems items, CancellationToken cancellationToken) =>
            await OwnsAsync(db, UserId(user), id, cancellationToken) ? Results.Ok(await items.ClassifyAsync(id, request, cancellationToken)) : Results.NotFound());
        teacher.MapPost("/items/{id:guid}/actions/{action}", async (Guid id, string action, ContentItemActionRequest request, ClaimsPrincipal user,
                ContentDbContext db, IContentItems items, CancellationToken cancellationToken) =>
            !Actions.TryGetValue(action, out var known) || !await OwnsAsync(db, UserId(user), id, cancellationToken) ? Results.NotFound()
                : Results.Ok(await items.ActAsync(id, known, request, UserId(user), cancellationToken)));
    }

    /// <summary>The teacher's library, made the first time they ask; a closed one is open again while they teach.</summary>
    private static async Task<ContentLibrary> LibraryAsync(ContentDbContext db, Guid teacherId, TimeProvider clock, CancellationToken cancellationToken)
    {
        var library = await db.Libraries.FirstOrDefaultAsync(item => item.OwnerUserId == teacherId, cancellationToken);
        if (library is not null) return library;
        library = ContentLibrary.CreateForTeacher(teacherId, clock.GetUtcNow().UtcDateTime);
        db.Libraries.Add(library);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException)
        {
            // Two first requests at the same moment: the other one made it.
            db.Entry(library).State = EntityState.Detached;
            library = await db.Libraries.SingleAsync(item => item.OwnerUserId == teacherId, cancellationToken);
        }
        return library;
    }

    private static Task<bool> OwnsAsync(ContentDbContext db, Guid teacherId, Guid itemId, CancellationToken cancellationToken) =>
        (from item in db.Items join library in db.Libraries on item.LibraryId equals library.Id
         where item.Id == itemId && library.OwnerUserId == teacherId select item.Id).AnyAsync(cancellationToken);

    private static Guid UserId(ClaimsPrincipal user) => Guid.Parse(user.FindFirstValue("sub")!);
}
