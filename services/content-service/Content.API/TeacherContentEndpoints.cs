using System.Security.Claims;
using Content.Application;
using Content.Domain;
using Content.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace Content.API;

/// <summary>
/// ADR-004 L4.1 (decision 8): a teacher's own library. The teacher writes, publishes without review and may offer an item
/// to the platform's editors. Every call works only on the caller's library; another library's item answers 404.
/// Teachers upload pictures and PDF documents (video and audio stay in the studio: they need the media worker).
/// </summary>
public static class TeacherContentEndpoints
{
    public const string TeachPermission = "Permissions.Learning.Teach";
    /// <summary>A teacher library holds at most this many items (the storage limit of the first release).</summary>
    public const int MaxItems = 500;
    /// <summary>ADR-004 L4.1: a teacher library holds at most this many bytes of files (pictures and PDF documents only).</summary>
    public const long MaxBytes = 300L * 1024 * 1024;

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
            var bytes = await db.Assets.Where(asset => asset.LibraryId == library.Id).SumAsync(asset => (long?)asset.SizeBytes, cancellationToken) ?? 0;
            return Results.Ok(new { library = LibraryResponse.From(library), items = count, maxItems = MaxItems, bytes, maxBytes = MaxBytes });
        });
        // The curriculum the place picker shows (read only, as in the studio).
        teacher.MapGet("/curriculum/exams", (ICurriculumDirectory curriculum, CancellationToken cancellationToken) => curriculum.ExamsAsync(cancellationToken));
        teacher.MapGet("/curriculum/lessons", (string? exam, int? grade, ICurriculumDirectory curriculum, CancellationToken cancellationToken) =>
            curriculum.LessonsAsync(exam, grade, cancellationToken));
        teacher.MapGet("/curriculum/lessons/{id:guid}/tree", async (Guid id, ICurriculumDirectory curriculum, CancellationToken cancellationToken) =>
            await curriculum.LessonTreeAsync(id, cancellationToken) is { } tree ? Results.Ok(tree) : Results.NotFound());
        teacher.MapGet("/items", async (ContentType? type, ContentStatus? status, string? search, Guid? topicId, int? page, int? pageSize, ClaimsPrincipal user,
            ContentDbContext db, TimeProvider clock, IContentItems items, CancellationToken cancellationToken) =>
        {
            var library = await LibraryAsync(db, UserId(user), clock, cancellationToken);
            return Results.Ok(await items.ListAsync(new ContentItemQuery(library.Id, type, status, search, TopicId: topicId, Page: page ?? 1, PageSize: pageSize ?? 50),
                cancellationToken));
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
        // Files: pictures and PDF documents (no video or audio: they need the media worker), within the library's limit.
        teacher.MapGet("/assets", async (string? mediaType, int? page, ClaimsPrincipal user, ContentDbContext db, TimeProvider clock, IContentAssets assets,
            CancellationToken cancellationToken) =>
        {
            var library = await LibraryAsync(db, UserId(user), clock, cancellationToken);
            return Results.Ok(await assets.ListAsync(library.Id, mediaType, page ?? 1, 40, cancellationToken));
        });
        teacher.MapPost("/assets", async (HttpRequest request, ClaimsPrincipal user, ContentDbContext db, TimeProvider clock, IContentAssets assets,
            CancellationToken cancellationToken) =>
        {
            if (!request.HasFormContentType) return Results.BadRequest(new { success = false, code = "Content.AssetForm", message = "Dosyayı form olarak gönder." });
            var form = await request.ReadFormAsync(cancellationToken);
            if (form.Files.GetFile("file") is not { } file) return Results.BadRequest(new { success = false, code = "Content.AssetForm", message = "Bir dosya seç." });
            var head = new byte[64 * 1024];
            int read;
            await using (var peek = file.OpenReadStream()) read = await peek.ReadAtLeastAsync(head, head.Length, throwOnEndOfStream: false, cancellationToken);
            var sniffed = ContentAssetRules.Sniff(head.AsSpan(0, read));
            if (sniffed is not { } kind || !(kind.MediaType.StartsWith("image/", StringComparison.Ordinal) || kind.MediaType == "application/pdf"))
                return Results.BadRequest(new { success = false, code = "Content.TeacherAssetType", message = "Kütüphanene yalnız görsel (PNG, JPEG, GIF, WebP) ve PDF yükleyebilirsin." });
            var library = await LibraryAsync(db, UserId(user), clock, cancellationToken);
            var used = await db.Assets.Where(asset => asset.LibraryId == library.Id).SumAsync(asset => (long?)asset.SizeBytes, cancellationToken) ?? 0;
            if (used + file.Length > MaxBytes)
                return Results.BadRequest(new { success = false, code = "Content.LibraryStorageFull",
                    message = $"Kütüphanendeki dosyalar en çok {MaxBytes / 1024 / 1024} MB olabilir; şu an {used / 1024 / 1024} MB dolu." });
            await using var stream = file.OpenReadStream();
            var (asset, created) = await assets.UploadAsync(library.Id, file.FileName, stream, file.Length, UserId(user), cancellationToken);
            return created ? Results.Created($"{ContentEndpoints.Prefix}/teacher/assets/{asset.Id}", asset) : Results.Ok(asset);
        });
        teacher.MapGet("/assets/{id:guid}/file", async (Guid id, ClaimsPrincipal user, HttpResponse response, ContentDbContext db, IContentAssets assets,
            CancellationToken cancellationToken) =>
        {
            var owns = await (from asset in db.Assets join library in db.Libraries on asset.LibraryId equals library.Id
                              where asset.Id == id && library.OwnerUserId == UserId(user) select asset.Id).AnyAsync(cancellationToken);
            if (!owns || await assets.OpenAsync(id, cancellationToken) is not { } opened) return Results.NotFound();
            response.Headers.CacheControl = "private, max-age=31536000, immutable";
            response.Headers["X-Content-Type-Options"] = "nosniff";
            response.Headers["Content-Security-Policy"] = "default-src 'none'; sandbox";
            return Results.Stream(opened.Content, opened.Asset.MediaType, fileDownloadName: null, enableRangeProcessing: false);
        });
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
