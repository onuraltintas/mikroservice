using System.Security.Claims;
using Curriculum.Application;
using EduPlatform.Shared.Security.Services;
using Microsoft.AspNetCore.Mvc;

namespace Curriculum.API;

public static class CurriculumPolicies
{
    /// <summary>F0: the system admin. The "Müfredat Yönetimi" screens move here at the cut-over (ADR-003, step 4).</summary>
    public const string Admin = "CurriculumAdmin";
}

public static class CurriculumEndpoints
{
    public const string Prefix = "/api/curriculum/v1";
    public const string InternalPrefix = "/internal/curriculum/v1";

    public static void MapCurriculumEndpoints(this WebApplication app)
    {
        var admin = app.MapGroup(Prefix).RequireAuthorization(CurriculumPolicies.Admin);

        admin.MapGet("/exams", (ICurriculumReader reader, CancellationToken cancellationToken) => reader.ListExamsAsync(cancellationToken));
        admin.MapGet("/lessons", ([FromQuery] string? exam, [FromQuery] int? grade, ICurriculumReader reader, CancellationToken cancellationToken) =>
            reader.ListLessonsAsync(exam, grade, cancellationToken));
        admin.MapGet("/lessons/{id:guid}/tree", async (Guid id, ICurriculumReader reader, CancellationToken cancellationToken) =>
            await reader.GetLessonTreeAsync(id, cancellationToken) is { } tree ? Results.Ok(tree) : Results.NotFound());
        admin.MapGet("/topics/{id:guid}/outcomes", async (Guid id, ICurriculumReader reader, CancellationToken cancellationToken) =>
            await reader.ListTopicOutcomesAsync(id, cancellationToken) is { } outcomes ? Results.Ok(outcomes) : Results.NotFound());

        // "Müfredat Yönetimi" (ADR-003, step 4b): the tree's nodes. Every edit records one change set for the read copies.
        var management = admin.MapGroup("/management").AddEndpointFilter(ManagementErrors);
        management.MapGet("/children", ([AsParameters] CurriculumChildrenQuery query, ICurriculumManagement service, CancellationToken cancellationToken) =>
            service.ChildrenAsync(query, cancellationToken));
        management.MapGet("/{kind}/{id:guid}", (string kind, Guid id, ICurriculumManagement service, CancellationToken cancellationToken) =>
            service.GetAsync(kind, id, cancellationToken));
        management.MapPost("/{kind}", (string kind, CurriculumSaveRequest request, ClaimsPrincipal user, ICurriculumManagement service,
            CancellationToken cancellationToken) => service.SaveAsync(kind, null, request, UserId(user), cancellationToken));
        management.MapPut("/{kind}/{id:guid}", (string kind, Guid id, CurriculumSaveRequest request, ClaimsPrincipal user, ICurriculumManagement service,
            CancellationToken cancellationToken) => service.SaveAsync(kind, id, request, UserId(user), cancellationToken));
        management.MapPost("/{kind}/{id:guid}/move", (string kind, Guid id, CurriculumMoveRequest request, ClaimsPrincipal user, ICurriculumManagement service,
            CancellationToken cancellationToken) => service.MoveAsync(kind, id, request, UserId(user), cancellationToken));
        management.MapPut("/{kind}/{id:guid}/status", (string kind, Guid id, CurriculumStatusRequest request, ClaimsPrincipal user, ICurriculumManagement service,
            CancellationToken cancellationToken) => service.SetActiveAsync(kind, id, request, UserId(user), cancellationToken));

        // Step 4b, second part: the link review queue, outcome sources, YKS scopes and bulk status (Koçluk's tools).
        management.MapGet("/links", ([AsParameters] CurriculumLinkQuery query, ICurriculumTools tools, CancellationToken cancellationToken) =>
            tools.LinksAsync(query, cancellationToken));
        management.MapGet("/links/sources", (ICurriculumTools tools, CancellationToken cancellationToken) => tools.LinkSourcesAsync(cancellationToken));
        management.MapPost("/links/review", (CurriculumLinkReviewRequest request, ClaimsPrincipal user, ICurriculumTools tools, CancellationToken cancellationToken) =>
            tools.ReviewLinksAsync(request, UserId(user), cancellationToken));
        management.MapGet("/outcomes/{id:guid}/topics", (Guid id, ICurriculumTools tools, CancellationToken cancellationToken) =>
            tools.OutcomeTopicsAsync(id, cancellationToken));
        management.MapGet("/outcomes/{id:guid}/source", (Guid id, ICurriculumTools tools, CancellationToken cancellationToken) =>
            tools.OutcomeSourceAsync(id, cancellationToken));
        management.MapPut("/outcomes/{id:guid}/source", (Guid id, CurriculumOutcomeSourceRequest request, ClaimsPrincipal user, ICurriculumTools tools,
            CancellationToken cancellationToken) => tools.SaveOutcomeSourceAsync(id, request, UserId(user), cancellationToken));
        management.MapGet("/yks-test-codes", (ICurriculumTools tools, CancellationToken cancellationToken) => tools.YksTestCodesAsync(cancellationToken));
        management.MapGet("/topics/{id:guid}/yks-scopes", (Guid id, ICurriculumTools tools, CancellationToken cancellationToken) =>
            tools.YksScopesAsync(id, cancellationToken));
        management.MapPut("/topics/{id:guid}/yks-scopes", (Guid id, CurriculumYksScopeRequest request, ClaimsPrincipal user, ICurriculumTools tools,
            CancellationToken cancellationToken) => tools.SaveYksScopesAsync(id, request, UserId(user), cancellationToken));
        management.MapGet("/exams/{id:guid}/sessions", (Guid id, ICurriculumTools tools, CancellationToken cancellationToken) =>
            tools.ExamSessionsAsync(id, cancellationToken));
        management.MapPut("/exams/{id:guid}/sessions", (Guid id, CurriculumExamSessionsRequest request, ClaimsPrincipal user, ICurriculumTools tools,
            CancellationToken cancellationToken) => tools.SaveExamSessionsAsync(id, request, UserId(user), cancellationToken));
        // ADR-003 A4a: duration estimates, topic minutes and yield weights, and the quality report, moved from Koçluk.
        management.MapGet("/outcomes/{id:guid}/estimates", (Guid id, ICurriculumTools tools, CancellationToken cancellationToken) =>
            tools.EstimatesAsync(id, cancellationToken));
        management.MapPost("/outcomes/{id:guid}/estimates", (Guid id, CurriculumEstimateRequest request, ClaimsPrincipal user, ICurriculumTools tools,
            CancellationToken cancellationToken) => tools.CreateEstimateAsync(id, request, UserId(user), cancellationToken));
        management.MapPut("/outcomes/{id:guid}/estimates/{estimateId:guid}/publication", (Guid id, Guid estimateId,
            CurriculumEstimatePublicationRequest request, ClaimsPrincipal user, ICurriculumTools tools, CancellationToken cancellationToken) =>
            tools.SetEstimatePublicationAsync(id, estimateId, request, UserId(user), cancellationToken));
        management.MapPost("/topics/study", (CurriculumTopicPatchRequest request, ClaimsPrincipal user, ICurriculumTools tools,
            CancellationToken cancellationToken) => tools.PatchTopicsAsync(request, UserId(user), cancellationToken));
        management.MapGet("/quality", ([FromQuery] string? examCode, [FromQuery] Guid? lessonId, [FromQuery] string? issue, [FromQuery] int? page,
            [FromQuery] int? pageSize, ICurriculumTools tools, CancellationToken cancellationToken) =>
            tools.QualityAsync(examCode, lessonId, issue, page ?? 1, pageSize ?? 50, cancellationToken));
        management.MapGet("/quality/export.csv", async ([FromQuery] string? examCode, [FromQuery] Guid? lessonId, [FromQuery] string? issue,
            ICurriculumTools tools, CancellationToken cancellationToken) =>
            Results.File(await tools.QualityCsvAsync(examCode, lessonId, issue, cancellationToken), "text/csv; charset=utf-8", "mufredat-kalite.csv"));
        // "Hedefler ve puan modelleri" (ADR-003 B2): the target catalog and the yearly score models, moved from Koçluk.
        management.MapGet("/targets/programs", ([AsParameters] TargetProgramQuery query, ITargetReader targets, CancellationToken cancellationToken) =>
            targets.ProgramsAsync(query, cancellationToken));
        management.MapGet("/targets/programs/{id:guid}", (Guid id, ITargetManagement targets, CancellationToken cancellationToken) =>
            targets.ProgramAsync(id, cancellationToken));
        management.MapPost("/targets/programs", (TargetProgramSaveRequest request, ClaimsPrincipal user, ITargetManagement targets,
            CancellationToken cancellationToken) => targets.SaveProgramAsync(null, request, UserId(user), cancellationToken));
        management.MapPut("/targets/programs/{id:guid}", (Guid id, TargetProgramSaveRequest request, ClaimsPrincipal user, ITargetManagement targets,
            CancellationToken cancellationToken) => targets.SaveProgramAsync(id, request, UserId(user), cancellationToken));
        management.MapPatch("/targets/programs/{id:guid}/status", (Guid id, TargetStatusRequest request, ClaimsPrincipal user, ITargetManagement targets,
            CancellationToken cancellationToken) => targets.SetProgramActiveAsync(id, request, UserId(user), cancellationToken));
        management.MapGet("/targets/schools", ([AsParameters] TargetSchoolQuery query, ITargetReader targets, CancellationToken cancellationToken) =>
            targets.SchoolsAsync(query, cancellationToken));
        management.MapGet("/targets/schools/{id:guid}", (Guid id, ITargetManagement targets, CancellationToken cancellationToken) =>
            targets.SchoolAsync(id, cancellationToken));
        management.MapPost("/targets/schools", (TargetSchoolSaveRequest request, ClaimsPrincipal user, ITargetManagement targets,
            CancellationToken cancellationToken) => targets.SaveSchoolAsync(null, request, UserId(user), cancellationToken));
        management.MapPut("/targets/schools/{id:guid}", (Guid id, TargetSchoolSaveRequest request, ClaimsPrincipal user, ITargetManagement targets,
            CancellationToken cancellationToken) => targets.SaveSchoolAsync(id, request, UserId(user), cancellationToken));
        management.MapPatch("/targets/schools/{id:guid}/status", (Guid id, TargetStatusRequest request, ClaimsPrincipal user, ITargetManagement targets,
            CancellationToken cancellationToken) => targets.SetSchoolActiveAsync(id, request, UserId(user), cancellationToken));
        management.MapGet("/targets/audit", ([FromQuery] string? kind, [FromQuery] string? entityId, [FromQuery] int? limit, ITargetManagement targets,
            CancellationToken cancellationToken) => targets.AuditAsync(kind, entityId, limit ?? 100, cancellationToken));
        management.MapGet("/score-models", ([FromQuery] int? year, ITargetReader targets, CancellationToken cancellationToken) =>
            targets.ScoreModelsAsync(year, cancellationToken));
        // With a UTF-8 BOM, so spreadsheet programs read the Turkish letters (as Koçluk served it).
        management.MapGet("/score-models/template", (ITargetManagement targets) =>
            Results.File(System.Text.Encoding.UTF8.GetPreamble().Concat(System.Text.Encoding.UTF8.GetBytes(targets.ScoreModelTemplate() + "\n")).ToArray(),
                "text/csv; charset=utf-8", "puan-tahmini-sablonu.csv"));
        management.MapPost("/score-models/preview", (ScoreModelFileRequest request, ITargetManagement targets, CancellationToken cancellationToken) =>
            targets.PreviewScoreModelsAsync(request, cancellationToken));
        management.MapPost("/score-models/apply", (ScoreModelFileRequest request, ClaimsPrincipal user, ITargetManagement targets,
            CancellationToken cancellationToken) => targets.ApplyScoreModelsAsync(request, UserId(user), cancellationToken));
        management.MapGet("/score-models/history", ([FromQuery] int? year, ITargetManagement targets, CancellationToken cancellationToken) =>
            targets.ScoreModelHistoryAsync(year, cancellationToken));
        management.MapPost("/score-models/history/{id:guid}/restore", (Guid id, ScoreModelReasonRequest request, ClaimsPrincipal user,
            ITargetManagement targets, CancellationToken cancellationToken) => targets.RestoreScoreModelAsync(id, request, UserId(user), cancellationToken));
        management.MapPost("/score-models/{year:int}/{scoreType}/delete", async (int year, string scoreType, ScoreModelReasonRequest request,
            ClaimsPrincipal user, ITargetManagement targets, CancellationToken cancellationToken) =>
        {
            await targets.DeleteScoreModelAsync(year, scoreType, request, UserId(user), cancellationToken);
            return Results.NoContent();
        });
        management.MapGet("/versions", (ICurriculumTools tools, CancellationToken cancellationToken) => tools.VersionsAsync(cancellationToken));
        management.MapPost("/versions", (CurriculumVersionCreateRequest request, ClaimsPrincipal user, ICurriculumTools tools, CancellationToken cancellationToken) =>
            tools.CreateVersionAsync(request, UserId(user), cancellationToken));
        management.MapPut("/versions/{id:guid}/publication", (Guid id, CurriculumVersionPublishRequest request, ClaimsPrincipal user, ICurriculumTools tools,
            CancellationToken cancellationToken) => tools.PublishVersionAsync(id, request, UserId(user), cancellationToken));
        // ADR-003 A4 (09.12.2026): change history, and bulk import of the lesson–unit–topic tree (preview, then apply).
        management.MapGet("/change-sets", ([FromQuery] string? search, [FromQuery] string? list, [FromQuery] int? page, [FromQuery] int? pageSize,
            ICurriculumHistory history, CancellationToken cancellationToken) => history.ListAsync(search, list, page ?? 1, pageSize ?? 25, cancellationToken));
        management.MapGet("/change-sets/{sequence:long}", (long sequence, ICurriculumHistory history, CancellationToken cancellationToken) =>
            history.GetAsync(sequence, cancellationToken));
        management.MapGet("/imports/template", () => Results.Ok(CurriculumImportTemplate.Example));
        management.MapPost("/imports/preview", (CurriculumImportPackage package, ICurriculumImports imports, CancellationToken cancellationToken) =>
            imports.PreviewAsync(package, cancellationToken));
        management.MapPost("/imports/apply", (CurriculumImportRequest request, ClaimsPrincipal user, ICurriculumImports imports,
            CancellationToken cancellationToken) => imports.ApplyAsync(request, UserId(user), cancellationToken));
        management.MapPost("/bulk/status", (CurriculumBulkStatusRequest request, ClaimsPrincipal user, ICurriculumTools tools, CancellationToken cancellationToken) =>
            tools.BulkStatusAsync(request, UserId(user), cancellationToken));

        // Not under /api: the gateway never routes it. Read copies (Koçluk, the content service) call it with the shared
        // service key when they see a gap in the change-set sequence (ADR-003, decision 5).
        app.MapGet($"{InternalPrefix}/change-sets", async ([FromQuery] long? after, [FromQuery] int? limit, HttpRequest request,
                IConfiguration configuration, ICurriculumReader reader, CancellationToken cancellationToken) =>
            !InternalServiceAuthentication.IsValid(request, configuration)
                ? Results.Unauthorized()
                : after is < 0
                    ? Results.BadRequest()
                    : Results.Ok(await reader.ListChangeSetsAsync(after ?? 0, limit ?? 100, cancellationToken)))
            .AllowAnonymous();

        // Shadow mode (ADR-003, step 3): a read copy compares its rows with the whole curriculum, also with the service key only.
        app.MapGet($"{InternalPrefix}/snapshot", async (HttpRequest request, IConfiguration configuration, ICurriculumReader reader,
                CancellationToken cancellationToken) =>
            !InternalServiceAuthentication.IsValid(request, configuration)
                ? Results.Unauthorized()
                : Results.Text(await reader.GetSnapshotJsonAsync(cancellationToken), "application/json"))
            .AllowAnonymous();

        // Other services keep only curriculum ids and ask here (ADR-003 amendment, 07.12.2026): names, paths and whether a
        // place fits the tree. Service key only; not routed by the gateway.
        // Read routes for services, the same reads the admin has, plus a lesson's whole bundle for planning.
        var service = app.MapGroup(InternalPrefix).AllowAnonymous().AddEndpointFilter(ServiceKeyOnly);
        service.MapGet("/exams", (ICurriculumReader reader, CancellationToken cancellationToken) => reader.ListExamsAsync(cancellationToken));
        service.MapGet("/lessons", ([FromQuery] string? exam, [FromQuery] int? grade, ICurriculumReader reader, CancellationToken cancellationToken) =>
            reader.ListLessonsAsync(exam, grade, cancellationToken));
        service.MapGet("/lessons/{id:guid}/bundle", async (Guid id, ICurriculumReader reader, CancellationToken cancellationToken) =>
            await reader.GetLessonBundleAsync(id, cancellationToken) is { } bundle ? Results.Ok(bundle) : Results.NotFound());
        service.MapPost("/outcomes/resolve", async (OutcomeResolveRequest request, ICurriculumReader reader, CancellationToken cancellationToken) =>
            (request.OutcomeIds?.Count ?? 0) > ICurriculumReader.MaxResolve || (request.EstimateIds?.Count ?? 0) > ICurriculumReader.MaxResolve
                ? Results.BadRequest()
                : Results.Ok(await reader.ResolveOutcomesAsync(request, cancellationToken)));
        service.MapGet("/curriculum-versions", (ICurriculumReader reader, CancellationToken cancellationToken) => reader.ListVersionsAsync(cancellationToken));
        service.MapGet("/exam-sessions", (ICurriculumReader reader, CancellationToken cancellationToken) => reader.ListExamSessionsAsync(cancellationToken));
        // Targets and placement (ADR-003 B2): exam formats, score types, the target catalog, score models and scores.
        service.MapGet("/exam-formats", (ITargetReader targets) => targets.ExamFormats());
        service.MapGet("/score-types", (ITargetReader targets) => targets.ScoreTypes());
        service.MapGet("/targets/admissions", ([AsParameters] TargetAdmissionFilter filter, ITargetReader targets, CancellationToken cancellationToken) =>
            targets.AdmissionsAsync(filter, cancellationToken));
        service.MapGet("/targets/admissions/facets", ([AsParameters] TargetAdmissionFilter filter, ITargetReader targets,
            CancellationToken cancellationToken) => targets.AdmissionFacetsAsync(filter, cancellationToken));
        // Koçluk's wizard lists (B3.2b).
        var lists = service.MapGroup("/targets/lists");
        lists.MapGet("/school-cities", (ITargetLists targets, CancellationToken cancellationToken) => targets.SchoolCitiesAsync(cancellationToken));
        lists.MapGet("/school-types", ([FromQuery] string? city, ITargetLists targets, CancellationToken cancellationToken) =>
            targets.SchoolTypesAsync(city, cancellationToken));
        lists.MapGet("/schools", ([FromQuery] string? city, [FromQuery] string? type, [FromQuery] string? search, [FromQuery] int? page,
            [FromQuery] string? district, ITargetLists targets, CancellationToken cancellationToken) =>
            targets.SchoolsAsync(city, type, search, page ?? 1, cancellationToken, district));
        lists.MapGet("/schools/{id:guid}/own-type", async (Guid id, ITargetLists targets, CancellationToken cancellationToken) =>
            Results.Ok(new { type = await targets.OwnSchoolTypeAsync(id, cancellationToken) }));
        lists.MapGet("/program-cities", ([FromQuery] string? programType, [FromQuery] string? scoreType, ITargetLists targets,
            CancellationToken cancellationToken) => targets.ProgramCitiesAsync(programType, scoreType, cancellationToken));
        lists.MapGet("/universities", ([FromQuery] string? programType, [FromQuery] string? scoreType, [FromQuery] string? city, [FromQuery] string? search,
            ITargetLists targets, CancellationToken cancellationToken) => targets.UniversitiesAsync(programType, scoreType, city, search, cancellationToken));
        lists.MapGet("/programs", ([FromQuery] string? programType, [FromQuery] string? scoreType, [FromQuery] string? city, [FromQuery] string? university,
            [FromQuery] string? search, [FromQuery] int? page, ITargetLists targets, CancellationToken cancellationToken) =>
            targets.ProgramsAsync(programType, scoreType, city, university, search, page ?? 1, cancellationToken));
        lists.MapGet("/program-fields", ([FromQuery] string? search, ITargetLists targets, CancellationToken cancellationToken) =>
            targets.ProgramFieldsAsync(search, cancellationToken));
        service.MapGet("/targets/programs", ([AsParameters] TargetProgramQuery query, ITargetReader targets, CancellationToken cancellationToken) =>
            targets.ProgramsAsync(query, cancellationToken));
        service.MapGet("/targets/schools", ([AsParameters] TargetSchoolQuery query, ITargetReader targets, CancellationToken cancellationToken) =>
            targets.SchoolsAsync(query, cancellationToken));
        service.MapPost("/targets/resolve", (TargetResolveRequest request, ITargetReader targets, CancellationToken cancellationToken) =>
            targets.ResolveAsync(request, cancellationToken));
        service.MapGet("/score-models", ([FromQuery] int? year, ITargetReader targets, CancellationToken cancellationToken) =>
            targets.ScoreModelsAsync(year, cancellationToken));
        service.MapPost("/score", async (ScoreRequest request, ITargetReader targets, CancellationToken cancellationToken) =>
            await targets.ScoreAsync(request, cancellationToken) is { } score ? Results.Ok(score) : Results.NotFound());
        service.MapGet("/sequence", async (ICurriculumReader reader, CancellationToken cancellationToken) =>
            Results.Ok(new { sequence = await reader.CurrentSequenceAsync(cancellationToken) }));

        app.MapPost($"{InternalPrefix}/resolve", async (ResolveRequest body, HttpRequest request, IConfiguration configuration,
                ICurriculumReader reader, CancellationToken cancellationToken) =>
            !InternalServiceAuthentication.IsValid(request, configuration)
                ? Results.Unauthorized()
                : (body.Ids?.Count ?? 0) > ICurriculumReader.MaxResolve
                    ? Results.BadRequest()
                    : Results.Ok(await reader.ResolveAsync(body.Ids ?? [], cancellationToken)))
            .AllowAnonymous();
        app.MapPost($"{InternalPrefix}/placements/check", async (PlacementRequest body, HttpRequest request, IConfiguration configuration,
                ICurriculumReader reader, CancellationToken cancellationToken) =>
            !InternalServiceAuthentication.IsValid(request, configuration)
                ? Results.Unauthorized()
                : Results.Ok(await reader.CheckPlacementAsync(body, cancellationToken)))
            .AllowAnonymous();
    }

    /// <summary>The admin's id (the policy requires a valid "sub").</summary>
    private static Guid UserId(ClaimsPrincipal user) => Guid.TryParse(user.FindFirstValue("sub"), out var id) ? id : Guid.Empty;

    /// <summary>A record that changed meanwhile is a 409 the screen answers by reopening it; an unknown record is a 404.</summary>
    private static async ValueTask<object?> ManagementErrors(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        try
        {
            return await next(context);
        }
        catch (CurriculumConflictException conflict)
        {
            return Results.Problem(conflict.Message, statusCode: StatusCodes.Status409Conflict, title: "Conflict",
                extensions: new Dictionary<string, object?> { ["code"] = conflict.Code });
        }
        catch (KeyNotFoundException missing)
        {
            return Results.Problem(missing.Message, statusCode: StatusCodes.Status404NotFound, title: "Not Found",
                extensions: new Dictionary<string, object?> { ["code"] = "Curriculum.NotFound" });
        }
    }

    /// <summary>Internal read routes take the shared service key only (no user token; the gateway never routes them).</summary>
    private static async ValueTask<object?> ServiceKeyOnly(EndpointFilterInvocationContext context, EndpointFilterDelegate next) =>
        InternalServiceAuthentication.IsValid(context.HttpContext.Request, context.HttpContext.RequestServices.GetRequiredService<IConfiguration>())
            ? await next(context)
            : Results.Unauthorized();
}
