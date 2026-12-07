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
    }
}
