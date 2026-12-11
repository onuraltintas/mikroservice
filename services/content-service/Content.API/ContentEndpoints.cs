using System.Security.Claims;
using Content.Application;
using Content.Domain;
using Content.Domain.Bodies;
using Content.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace Content.API;

public static class ContentPolicies
{
    /// <summary>The system admin: libraries.</summary>
    public const string Admin = "ContentAdmin";
    /// <summary>ADR-002 F1: anyone with a content permission (or the system admin) reads the studio; each write checks its own.</summary>
    public const string Studio = "ContentStudio";
    /// <summary>ADR-004 L4.1: teachers, kurs and kurum staff who may teach in maxöğren write in their own library.</summary>
    public const string Teacher = "ContentTeacher";
}

/// <summary>
/// ADR-002 F1 (09.12.2026): who may do what in the content studio. Authors create and edit drafts and send them to review;
/// reviewers approve or send back (never their own work, see <see cref="ContentItem.Approve"/>); publishers publish and
/// retire. The system admin may do everything.
/// </summary>
public static class ContentAccess
{
    public const string Author = "Permissions.Content.Author";
    public const string Review = "Permissions.Content.Review";
    public const string Publish = "Permissions.Content.Publish";

    public static bool HasUser(ClaimsPrincipal user) => Guid.TryParse(user.FindFirstValue("sub"), out var id) && id != Guid.Empty;

    public static bool Has(ClaimsPrincipal user, string permission) =>
        user.IsInRole("SystemAdmin") || user.HasClaim("permission", permission);

    public static bool InStudio(ClaimsPrincipal user) => Has(user, Author) || Has(user, Review) || Has(user, Publish);

    public static string For(ContentItemAction action) => action switch
    {
        ContentItemAction.Submit or ContentItemAction.NewDraft => Author,
        ContentItemAction.RequestChanges or ContentItemAction.Approve => Review,
        _ => Publish
    };

    /// <summary>403 with the Turkish reason when the user lacks the permission.</summary>
    public static IResult? Refuse(ClaimsPrincipal user, string permission) => Has(user, permission) ? null
        : Results.Json(new { success = false, code = "Content.Forbidden", message = permission switch
        {
            Author => "Bu işlem için içerik yazarı yetkisi gerekir.",
            Review => "Bu işlem için içerik inceleyici yetkisi gerekir.",
            _ => "Bu işlem için içerik yayımlama yetkisi gerekir."
        } }, statusCode: StatusCodes.Status403Forbidden);
}

/// <summary>The admin section "İçerik" (content studio): what the service knows, and the libraries.</summary>
public static class ContentEndpoints
{
    public const string Prefix = "/api/content/v1";
    /// <summary>The largest upload (audio, 200 MB) with room for the form around it.</summary>
    public const long MaxUploadBytes = ContentAssetRules.VideoLimit + 16 * 1024 * 1024;

    public static void MapContentEndpoints(this WebApplication app)
    {
        var admin = app.MapGroup(Prefix).RequireAuthorization(ContentPolicies.Admin).AddEndpointFilter(BodyIssuesFilter);
        var studio = app.MapGroup(Prefix).RequireAuthorization(ContentPolicies.Studio).AddEndpointFilter(BodyIssuesFilter);

        studio.MapGet("/capabilities", () => Results.Ok(CapabilitiesResponse.Current));
        studio.MapGet("/me", async (ClaimsPrincipal user, IContentStudioSettings settings, CancellationToken cancellationToken) => Results.Ok(new
        {
            canAuthor = ContentAccess.Has(user, ContentAccess.Author), canReview = ContentAccess.Has(user, ContentAccess.Review),
            canPublish = ContentAccess.Has(user, ContentAccess.Publish), canManageLibraries = user.IsInRole("SystemAdmin"),
            allowSelfApproval = await settings.AllowSelfApprovalAsync(cancellationToken)
        }));

        // 11.12.2026: studio settings; everyone in the studio reads them, the system admin changes them.
        studio.MapGet("/settings", (IContentStudioSettings settings, CancellationToken cancellationToken) => settings.GetAsync(cancellationToken));
        admin.MapPut("/settings", (StudioSettingsRequest request, ClaimsPrincipal user, IContentStudioSettings settings, CancellationToken cancellationToken) =>
            settings.SetAsync(request, UserId(user), cancellationToken));

        studio.MapGet("/libraries", (IContentLibraries libraries, CancellationToken cancellationToken) =>
            libraries.ListAsync(cancellationToken));
        studio.MapGet("/libraries/{id:guid}", async (Guid id, IContentLibraries libraries, CancellationToken cancellationToken) =>
            await libraries.GetAsync(id, cancellationToken) is { } library ? Results.Ok(library) : Results.NotFound());
        admin.MapPost("/libraries", async (CreateLibraryRequest request, IContentLibraries libraries, CancellationToken cancellationToken) =>
        {
            var library = await libraries.CreatePlatformAsync(request, cancellationToken);
            return Results.Created($"{Prefix}/libraries/{library.Id}", library);
        });

        // F1: content items and their numbered versions. Every change sends the revision the editor saw.
        studio.MapGet("/items", (Guid? libraryId, ContentType? type, ContentStatus? status, string? search, Guid? lessonId, Guid? topicId,
                Guid? outcomeId, int? grade, int? difficulty, int? page, int? pageSize, IContentItems items, CancellationToken cancellationToken) =>
            items.ListAsync(new ContentItemQuery(libraryId, type, status, search, lessonId, topicId, outcomeId, grade, difficulty, page ?? 1,
                pageSize ?? 50), cancellationToken));
        // ADR-004 L4.1: the editors' queue of teacher and kurum items offered to the platform, oldest first, a page at a time.
        studio.MapGet("/suggestions", async (LibraryOwnerType? ownerType, ContentType? type, string? search, int? page, int? pageSize, ContentDbContext db,
            CancellationToken cancellationToken) =>
        {
            var query = from item in db.Items.AsNoTracking() join library in db.Libraries.AsNoTracking() on item.LibraryId equals library.Id
                        where item.SuggestedAt != null && !item.IsRetired && library.OwnerType != LibraryOwnerType.Platform
                        select new { item, library };
            if (ownerType is { } owner) query = query.Where(row => row.library.OwnerType == owner);
            if (type is { } kind) query = query.Where(row => row.item.Type == kind);
            var text = (search ?? "").Trim();
            if (text.Length > 0)
            {
                // Turkish İ, I and ı are folded to i on both sides, so "ışık" finds "Işık".
                var pattern = "%" + (text.Length > 100 ? text[..100] : text).Replace("İ", "i").Replace("I", "i").Replace("ı", "i").Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_") + "%";
                query = query.Where(row => EF.Functions.ILike(row.item.Title.Replace("İ", "i").Replace("I", "i").Replace("ı", "i"), pattern, "\\") || EF.Functions.ILike(row.library.Name.Replace("İ", "i").Replace("I", "i").Replace("ı", "i"), pattern, "\\"));
            }
            var (at, size) = (Math.Max(1, page ?? 1), Math.Clamp(pageSize ?? 20, 1, 100));
            var total = await query.CountAsync(cancellationToken);
            var items = await query.OrderBy(row => row.item.SuggestedAt).ThenBy(row => row.item.Id).Skip((at - 1) * size).Take(size)
                .Select(row => new { row.item.Id, row.item.Title, row.item.Type, row.item.PublishedVersionNo, row.library.OwnerType, libraryName = row.library.Name,
                    row.item.SuggestedAt, row.item.SuggestedBy }).ToListAsync(cancellationToken);
            return Results.Ok(new { items, total, page = at, pageSize = size });
        });
        studio.MapGet("/items/{id:guid}", async (Guid id, IContentItems items, CancellationToken cancellationToken) =>
            await items.GetAsync(id, cancellationToken) is { } item ? Results.Ok(item) : Results.NotFound());
        studio.MapGet("/items/{id:guid}/versions/{versionNo:int}", async (Guid id, int versionNo, IContentItems items,
                CancellationToken cancellationToken) =>
            await items.GetVersionAsync(id, versionNo, cancellationToken) is { } version ? Results.Ok(version) : Results.NotFound());
        studio.MapPost("/items", async (CreateContentItemRequest request, ClaimsPrincipal user, IContentItems items,
            CancellationToken cancellationToken) =>
        {
            if (ContentAccess.Refuse(user, ContentAccess.Author) is { } refused) return refused;
            var item = await items.CreateAsync(request, UserId(user), cancellationToken);
            return Results.Created($"{Prefix}/items/{item.Id}", item);
        });
        studio.MapPut("/items/{id:guid}/draft", async (Guid id, EditDraftRequest request, ClaimsPrincipal user, IContentItems items,
                CancellationToken cancellationToken) =>
            ContentAccess.Refuse(user, ContentAccess.Author) ?? Results.Ok(await items.EditDraftAsync(id, request, UserId(user), cancellationToken)));
        studio.MapPut("/items/{id:guid}/details", async (Guid id, EditItemDetailsRequest request, ClaimsPrincipal user, IContentItems items,
                CancellationToken cancellationToken) =>
            ContentAccess.Refuse(user, ContentAccess.Author) ?? Results.Ok(await items.EditDetailsAsync(id, request, cancellationToken)));
        studio.MapPut("/items/{id:guid}/classification", async (Guid id, ClassifyItemRequest request, ClaimsPrincipal user, IContentItems items,
                CancellationToken cancellationToken) =>
            ContentAccess.Refuse(user, ContentAccess.Author) ?? Results.Ok(await items.ClassifyAsync(id, request, cancellationToken)));
        studio.MapPost("/items/{id:guid}/actions/{action}", async (Guid id, string action, ContentItemActionRequest request,
            ClaimsPrincipal user, IContentItems items, CancellationToken cancellationToken) =>
            !Actions.TryGetValue(action, out var known) ? Results.NotFound()
                : ContentAccess.Refuse(user, ContentAccess.For(known)) ?? Results.Ok(await items.ActAsync(id, known, request, UserId(user), cancellationToken)));

        // F1 studio: the curriculum the place picker shows, read from curriculum-service with the shared client (authors are not
        // curriculum admins, so they read here rather than in the Müfredat section).
        // F5 (09.12.2026): QTI 3.0 out (one question as an IMS package) and in (items as drafts in the chosen place).
        studio.MapGet("/items/{id:guid}/qti", async (Guid id, int? versionNo, IQtiTransfer qti, CancellationToken cancellationToken) =>
            await qti.ExportAsync(id, versionNo, cancellationToken) is { } package ? Results.File(package.Zip, "application/zip", package.FileName) : Results.NotFound());
        studio.MapPost("/imports/qti", async (HttpRequest request, ClaimsPrincipal user, IQtiTransfer qti, CancellationToken cancellationToken) =>
        {
            if (ContentAccess.Refuse(user, ContentAccess.Author) is { } refused) return refused;
            var (placement, file, _) = await ImportFormAsync(request, cancellationToken);
            if (placement is null || file is null) return ImportFormMissing();
            await using var stream = file.OpenReadStream();
            return Results.Ok(await qti.ImportAsync(placement, stream, UserId(user), cancellationToken));
        });

        // F5: Hızlı Okuma's texts and questions move here (the content admin runs it; a second run adds only what is new).
        admin.MapPost("/imports/reading-texts", async (ReadingTransferRequest request, ClaimsPrincipal user, IReadingTextTransfer transfer, CancellationToken cancellationToken) =>
            Results.Ok(await transfer.TransferAsync(request, UserId(user), cancellationToken)));

        // F5: AI question drafts (not saved; the author edits and saves them as ordinary drafts that go through review).
        studio.MapGet("/ai/status", (IQuestionDrafter drafter) => Results.Ok(new { enabled = drafter.Enabled }));
        studio.MapPost("/ai/question-drafts", async (QuestionDraftRequest request, ClaimsPrincipal user, IQuestionDrafter drafter, CancellationToken cancellationToken) =>
            ContentAccess.Refuse(user, ContentAccess.Author) ?? (drafter.Enabled
                ? Results.Ok(await drafter.DraftAsync(request, cancellationToken))
                : Results.Json(new { success = false, code = "Ai.NotConfigured", message = "Yapay zekâ taslakları bu ortamda açık değil." }, statusCode: StatusCodes.Status503ServiceUnavailable)));

        // ADR-005: before asking, the author sees where the drafts would be written, how long it takes and what it costs.
        studio.MapGet("/ai/question-drafts/estimate", async (string? route, ClaimsPrincipal user, IQuestionDrafter drafter, CancellationToken cancellationToken) =>
            ContentAccess.Refuse(user, ContentAccess.Author) ?? (drafter.Enabled
                ? Results.Ok(await drafter.EstimateAsync(route, cancellationToken))
                : Results.Json(new { success = false, code = "Ai.NotConfigured", message = "Yapay zekâ taslakları bu ortamda açık değil." }, statusCode: StatusCodes.Status503ServiceUnavailable)));

        // F5 (09.12.2026): the studio's view of the item statistics.
        studio.MapGet("/items/{id:guid}/statistics", (Guid id, IContentDelivery delivery, CancellationToken cancellationToken) =>
            delivery.StatisticsAsync(id, cancellationToken));

        // F2 (09.12.2026): test and mock-exam templates (the admin keeps them), the pick from the published pool, and the booklet.
        studio.MapGet("/templates", (bool? all, IAssessmentTemplates templates, CancellationToken cancellationToken) =>
            templates.ListAsync(all ?? false, cancellationToken));
        studio.MapGet("/templates/{id:guid}", async (Guid id, IAssessmentTemplates templates, CancellationToken cancellationToken) =>
            await templates.GetAsync(id, cancellationToken) is { } template ? Results.Ok(template) : Results.NotFound());
        admin.MapPost("/templates", async (TemplateRequest request, IAssessmentTemplates templates, CancellationToken cancellationToken) =>
        {
            var template = await templates.CreateAsync(request, cancellationToken);
            return Results.Created($"{Prefix}/templates/{template.Id}", template);
        });
        admin.MapPut("/templates/{id:guid}", (Guid id, TemplateRequest request, IAssessmentTemplates templates, CancellationToken cancellationToken) =>
            templates.UpdateAsync(id, request, cancellationToken));
        studio.MapPost("/assemblies/pick", async (PickRequest request, ClaimsPrincipal user, IAssessmentAssembly assembly, CancellationToken cancellationToken) =>
            ContentAccess.Refuse(user, ContentAccess.Author) ?? Results.Ok(await assembly.PickAsync(request, cancellationToken)));
        studio.MapGet("/items/{id:guid}/booklet", async (Guid id, int? versionNo, bool? withAnswers, IAssessmentAssembly assembly,
                CancellationToken cancellationToken) =>
            await assembly.BookletAsync(id, versionNo, withAnswers ?? false, cancellationToken) is { } booklet ? Results.Ok(booklet) : Results.NotFound());

        studio.MapGet("/curriculum/exams", (ICurriculumDirectory curriculum, CancellationToken cancellationToken) => curriculum.ExamsAsync(cancellationToken));
        studio.MapGet("/curriculum/lessons", (string? exam, int? grade, ICurriculumDirectory curriculum, CancellationToken cancellationToken) =>
            curriculum.LessonsAsync(exam, grade, cancellationToken));
        studio.MapGet("/curriculum/lessons/{id:guid}/tree", async (Guid id, ICurriculumDirectory curriculum, CancellationToken cancellationToken) =>
            await curriculum.LessonTreeAsync(id, cancellationToken) is { } tree ? Results.Ok(tree) : Results.NotFound());

        // F1 (09.12.2026): preview as the student sees it (no answers), or with the answers for the author.
        studio.MapGet("/items/{id:guid}/preview", async (Guid id, int? versionNo, bool? withAnswers, IContentItems items,
                CancellationToken cancellationToken) =>
            await items.PreviewAsync(id, versionNo, withAnswers ?? false, cancellationToken) is { } preview ? Results.Ok(preview) : Results.NotFound());

        // F1 (09.12.2026): questions from a spreadsheet; the place is chosen once for the file. Preview first, then import all or nothing.
        studio.MapGet("/imports/questions/template", (IQuestionImports imports) =>
            Results.File(imports.Template(), "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", "soru-sablonu.xlsx"));
        studio.MapPost("/imports/questions/preview", async (HttpRequest request, ClaimsPrincipal user, IQuestionImports imports,
            CancellationToken cancellationToken) =>
        {
            if (ContentAccess.Refuse(user, ContentAccess.Author) is { } refused) return refused;
            var (placement, file, _) = await ImportFormAsync(request, cancellationToken);
            if (placement is null || file is null) return ImportFormMissing();
            await using var stream = file.OpenReadStream();
            return Results.Ok(await imports.PreviewAsync(placement, stream, cancellationToken));
        });
        studio.MapPost("/imports/questions", async (HttpRequest request, ClaimsPrincipal user, IQuestionImports imports,
            CancellationToken cancellationToken) =>
        {
            if (ContentAccess.Refuse(user, ContentAccess.Author) is { } refused) return refused;
            var (placement, file, fingerprint) = await ImportFormAsync(request, cancellationToken);
            if (placement is null || file is null || string.IsNullOrEmpty(fingerprint)) return ImportFormMissing();
            await using var stream = file.OpenReadStream();
            return Results.Ok(await imports.ImportAsync(placement, stream, fingerprint, UserId(user), cancellationToken));
        });

        // F1 (09.12.2026): uploaded files. The type comes from the bytes; the same file in a library is stored once.
        studio.MapPost("/assets", async (HttpRequest request, ClaimsPrincipal user, IContentAssets assets, CancellationToken cancellationToken) =>
        {
            if (ContentAccess.Refuse(user, ContentAccess.Author) is { } refused) return refused;
            if (request.HttpContext.Features.Get<Microsoft.AspNetCore.Http.Features.IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } limit)
                limit.MaxRequestBodySize = MaxUploadBytes;
            if (!request.HasFormContentType) return Results.BadRequest(new { success = false, code = "Content.AssetForm", message = "Dosyayı form olarak gönderin." });
            var form = await request.ReadFormAsync(cancellationToken);
            if (form.Files.GetFile("file") is not { } file || !Guid.TryParse(form["libraryId"], out var libraryId))
                return Results.BadRequest(new { success = false, code = "Content.AssetForm", message = "Dosya ve kütüphane seçin." });
            await using var stream = file.OpenReadStream();
            var (asset, created) = await assets.UploadAsync(libraryId, file.FileName, stream, file.Length, UserId(user), cancellationToken);
            return created ? Results.Created($"{Prefix}/assets/{asset.Id}", asset) : Results.Ok(asset);
        });
        studio.MapGet("/assets", (Guid? libraryId, string? mediaType, int? page, int? pageSize, IContentAssets assets, CancellationToken cancellationToken) =>
            assets.ListAsync(libraryId, mediaType, page ?? 1, pageSize ?? 40, cancellationToken));
        studio.MapGet("/assets/{id:guid}", async (Guid id, IContentAssets assets, CancellationToken cancellationToken) =>
            await assets.GetAsync(id, cancellationToken) is { } asset ? Results.Ok(asset) : Results.NotFound());
        studio.MapGet("/assets/{id:guid}/file", async (Guid id, HttpResponse response, IContentAssets assets, CancellationToken cancellationToken) =>
        {
            if (await assets.OpenAsync(id, cancellationToken) is not { } opened) return Results.NotFound();
            // Immutable (a changed file is a new asset); never sniffed as something else; private to the studio.
            response.Headers.CacheControl = "private, max-age=31536000, immutable";
            response.Headers["X-Content-Type-Options"] = "nosniff";
            response.Headers["Content-Security-Policy"] = "default-src 'none'; sandbox";
            return Results.Stream(opened.Content, opened.Asset.MediaType, fileDownloadName: null, enableRangeProcessing: false);
        });
        // F4 (09.12.2026): a signed sandbox address for playing a package in the studio's preview.
        studio.MapPost("/assets/{id:guid}/sandbox-url", async (Guid id, ContentDbContext db, SandboxTokens tokens, SandboxOptions sandbox,
            CancellationToken cancellationToken) =>
        {
            if (await db.Packages.AsNoTracking().FirstOrDefaultAsync(p => p.AssetId == id, cancellationToken) is not { } package) return Results.NotFound();
            var (token, expires) = tokens.Issue(id);
            var entry = package.Kind == PackageKind.H5P ? SandboxEndpoints.H5PPlayer : package.EntryFile;
            return Results.Ok(new SandboxUrl($"{sandbox.BaseUrl.TrimEnd('/')}/{token}/{entry}", expires, package.Kind.ToString()));
        });
        studio.MapGet("/assets/{id:guid}/package", async (Guid id, ContentDbContext db, CancellationToken cancellationToken) =>
            await db.Packages.AsNoTracking().FirstOrDefaultAsync(p => p.AssetId == id, cancellationToken) is { } package ? Results.Ok(package) : Results.NotFound());

        // F3 (09.12.2026): the worker's state for a video, a retry after a failure, and its HLS files for the studio's player.
        studio.MapGet("/assets/{id:guid}/media-job", async (Guid id, IMediaJobs jobs, CancellationToken cancellationToken) =>
            await jobs.ForAssetAsync(id, cancellationToken) is { } job ? Results.Ok(job) : Results.NotFound());
        studio.MapPost("/assets/{id:guid}/media-job/retry", async (Guid id, ClaimsPrincipal user, IMediaJobs jobs, CancellationToken cancellationToken) =>
            ContentAccess.Refuse(user, ContentAccess.Author) ?? (await jobs.RetryAsync(id, cancellationToken) is { } job ? Results.Ok(job) : Results.NotFound()));
        studio.MapGet("/assets/{id:guid}/hls/{**path}", async (Guid id, string path, HttpResponse response, IAssetStorage storage, CancellationToken cancellationToken) =>
        {
            if (!HlsPath.IsMatch(path)) return Results.NotFound();
            if (await storage.OpenAsync(MediaJob.Folder(id) + path, cancellationToken) is not { } stream) return Results.NotFound();
            response.Headers.CacheControl = path.EndsWith(".m3u8", StringComparison.Ordinal) ? "private, no-cache" : "private, max-age=31536000, immutable";
            response.Headers["X-Content-Type-Options"] = "nosniff";
            return Results.Stream(stream, Content.API.Media.MediaWorker.HlsMediaType(path));
        });
    }

    /// <summary>The file names the worker writes: master.m3u8, 720p/index.m3u8, 720p/seg_0001.ts.</summary>
    private static readonly System.Text.RegularExpressions.Regex HlsPath = new(@"^([0-9]{3,4}p/)?[A-Za-z0-9_-]{1,40}\.(m3u8|ts)$");

    private static IResult ImportFormMissing() =>
        Results.BadRequest(new { success = false, code = "Content.ImportForm", message = "Dosya, kütüphane ve ders seçin." });

    private static async Task<(QuestionImportPlacement? Placement, IFormFile? File, string? Fingerprint)> ImportFormAsync(HttpRequest request,
        CancellationToken cancellationToken)
    {
        if (!request.HasFormContentType) return (null, null, null);
        var form = await request.ReadFormAsync(cancellationToken);
        static Guid? Id(string? value) => Guid.TryParse(value, out var id) && id != Guid.Empty ? id : null;
        var library = Id(form["libraryId"]); var lesson = Id(form["lessonId"]);
        if (library is null || lesson is null) return (null, form.Files.GetFile("file"), form["fingerprint"]);
        var placement = new QuestionImportPlacement(library.Value, lesson.Value, Id(form["unitId"]), Id(form["topicId"]),
            int.TryParse(form["grade"], out var grade) ? grade : null, form["examCodes"]);
        return (placement, form.Files.GetFile("file"), form["fingerprint"]);
    }

    /// <summary>The action names in the URL, kebab-case.</summary>
    public static readonly IReadOnlyDictionary<string, ContentItemAction> Actions = new Dictionary<string, ContentItemAction>(StringComparer.Ordinal)
    {
        ["submit"] = ContentItemAction.Submit,
        ["request-changes"] = ContentItemAction.RequestChanges,
        ["approve"] = ContentItemAction.Approve,
        ["publish"] = ContentItemAction.Publish,
        ["new-draft"] = ContentItemAction.NewDraft,
        ["retire"] = ContentItemAction.Retire,
        // ADR-004 L4.1: an editor may also publish or offer a teacher's item for them (the service refuses platform items).
        ["publish-own"] = ContentItemAction.PublishOwn,
        ["suggest"] = ContentItemAction.Suggest
    };

    /// <summary>
    /// A body or classification the rules turned down comes back as a 400 with every issue (path, code, message),
    /// so the editor can mark each field; the shared exception handler would only give the first message.
    /// </summary>
    internal static async ValueTask<object?> BodyIssuesFilter(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        try
        {
            return await next(context);
        }
        catch (ContentBodyRejectedException rejected)
        {
            return Results.Json(new { success = false, code = rejected.Code, message = rejected.Message, issues = rejected.Issues },
                statusCode: StatusCodes.Status400BadRequest);
        }
        catch (CurriculumUnavailableException unavailable)
        {
            return Results.Json(new { success = false, code = "Curriculum.Unavailable", message = unavailable.Message },
                statusCode: StatusCodes.Status503ServiceUnavailable);
        }
    }

    // The admin policy already requires a non-empty "sub".
    private static Guid UserId(ClaimsPrincipal user) => Guid.Parse(user.FindFirstValue("sub")!);
}
