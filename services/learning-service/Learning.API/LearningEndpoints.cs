using System.Security.Claims;
using Learning.Application;
using Learning.Domain;

namespace Learning.API;

public static class LearningPolicies
{
    /// <summary>A student signed in to maxöğren.</summary>
    public const string Student = "LearningStudent";

    /// <summary>Editors and the system admin: topic packages.</summary>
    public const string Manager = "LearningManager";

    /// <summary>Teachers, kurs and kurum staff, in any product: assignments and reports for their own students.</summary>
    public const string Teacher = "LearningTeacher";
}

public static class LearningAccess
{
    public static bool HasUser(ClaimsPrincipal user) => UserId(user) is not null;

    public static Guid? UserId(ClaimsPrincipal user) =>
        Guid.TryParse(user.FindFirstValue("sub") ?? user.FindFirstValue(ClaimTypes.NameIdentifier), out var id) && id != Guid.Empty ? id : null;

    public static bool Has(ClaimsPrincipal user, string permission) =>
        user.IsInRole("SystemAdmin") || user.HasClaim("permission", permission);

    public static bool IsStudent(ClaimsPrincipal user) =>
        user.IsInRole("Student") && string.Equals(user.FindFirstValue("platform_product"), LearningProduct.Code, StringComparison.Ordinal);

    /// <summary>The signed-in user's id; the policies have already checked it is there.</summary>
    public static Guid Id(ClaimsPrincipal user) => UserId(user) ?? throw new InvalidOperationException("No user id.");
}

public static class LearningEndpoints
{
    public const string Prefix = "/api/learning/v1";
    public const string InternalPrefix = "/internal/learning/v1";

    public static void MapLearningEndpoints(this WebApplication app)
    {
        // ADR-004 L1.4: the student's catalog. A lesson or topic the student may not study answers 404, like one that is not there.
        var student = app.MapGroup(Prefix).RequireAuthorization(LearningPolicies.Student);
        student.MapGet("/catalog", (ClaimsPrincipal user, IStudentCatalog catalog, CancellationToken cancellationToken) =>
            catalog.GetCatalogAsync(LearningAccess.Id(user), cancellationToken));
        student.MapGet("/lessons/{lessonId:guid}", async (Guid lessonId, ClaimsPrincipal user, IStudentCatalog catalog, CancellationToken cancellationToken) =>
            await catalog.GetLessonAsync(LearningAccess.Id(user), lessonId, cancellationToken) is { } page ? Results.Ok(page) : Results.NotFound());
        student.MapGet("/topics/{topicId:guid}", async (Guid topicId, ClaimsPrincipal user, IStudentCatalog catalog, CancellationToken cancellationToken) =>
            await catalog.GetTopicAsync(LearningAccess.Id(user), topicId, cancellationToken) is { } page ? Results.Ok(page) : Results.NotFound());
        student.MapGet("/items/{itemId:guid}", async (Guid itemId, ClaimsPrincipal user, IStudentCatalog catalog, CancellationToken cancellationToken) =>
            await catalog.OpenItemAsync(LearningAccess.Id(user), itemId, cancellationToken) is { } item ? Results.Ok(item) : Results.NotFound());

        // ADR-004 L1.5: study records, progress, tests and reports.
        student.MapPost("/items/{itemId:guid}/study", async (Guid itemId, StudyReportRequest request, ClaimsPrincipal user, IStudy study,
            CancellationToken cancellationToken) =>
            await study.ReportAsync(LearningAccess.Id(user), itemId, request, cancellationToken) is { } view ? Results.Ok(view) : Results.NotFound());
        student.MapGet("/topics/{topicId:guid}/progress", async (Guid topicId, ClaimsPrincipal user, IStudy study, CancellationToken cancellationToken) =>
            await study.TopicProgressAsync(LearningAccess.Id(user), topicId, cancellationToken) is { } view ? Results.Ok(view) : Results.NotFound());
        student.MapGet("/lessons/{lessonId:guid}/progress", (Guid lessonId, ClaimsPrincipal user, IStudy study, CancellationToken cancellationToken) =>
            study.LessonProgressAsync(LearningAccess.Id(user), lessonId, cancellationToken));
        student.MapGet("/reports", (ClaimsPrincipal user, IStudy study, CancellationToken cancellationToken) =>
            study.GetReportAsync(LearningAccess.Id(user), cancellationToken));
        student.MapPost("/items/{itemId:guid}/tests", async (Guid itemId, ClaimsPrincipal user, ITests tests, CancellationToken cancellationToken) =>
            await tests.StartAsync(LearningAccess.Id(user), itemId, cancellationToken) is { } view ? Results.Ok(view) : Results.NotFound());
        student.MapGet("/tests", (Guid? topicId, ClaimsPrincipal user, ITests tests, CancellationToken cancellationToken) =>
            tests.HistoryAsync(LearningAccess.Id(user), topicId, cancellationToken));
        student.MapGet("/tests/{sessionId:guid}", async (Guid sessionId, ClaimsPrincipal user, ITests tests, CancellationToken cancellationToken) =>
            await tests.GetAsync(LearningAccess.Id(user), sessionId, cancellationToken) is { } view ? Results.Ok(view) : Results.NotFound());
        student.MapPut("/tests/{sessionId:guid}/answers/{index:int}", async (Guid sessionId, int index, AnswerRequest request, ClaimsPrincipal user,
            ITests tests, CancellationToken cancellationToken) =>
            await tests.AnswerAsync(LearningAccess.Id(user), sessionId, index, request, cancellationToken) ? Results.NoContent() : Results.NotFound());
        student.MapPost("/tests/{sessionId:guid}/submit", async (Guid sessionId, ClaimsPrincipal user, ITests tests, CancellationToken cancellationToken) =>
            await tests.SubmitAsync(LearningAccess.Id(user), sessionId, cancellationToken) is { } view ? Results.Ok(view) : Results.NotFound());
        student.MapGet("/tests/{sessionId:guid}/result", async (Guid sessionId, ClaimsPrincipal user, ITests tests, CancellationToken cancellationToken) =>
            await tests.ResultAsync(LearningAccess.Id(user), sessionId, cancellationToken) is { } view ? Results.Ok(view) : Results.NotFound());

        // ADR-004 L1.6: favorites, notes, flagged questions, ratings.
        student.MapGet("/favorites", (ClaimsPrincipal user, ITracking tracking, CancellationToken cancellationToken) =>
            tracking.FavoritesAsync(LearningAccess.Id(user), cancellationToken));
        student.MapPost("/favorites", (FavoriteRequest request, ClaimsPrincipal user, ITracking tracking, CancellationToken cancellationToken) =>
            tracking.AddFavoriteAsync(LearningAccess.Id(user), request, cancellationToken));
        student.MapDelete("/favorites/{favoriteId:guid}", async (Guid favoriteId, ClaimsPrincipal user, ITracking tracking, CancellationToken cancellationToken) =>
            await tracking.RemoveFavoriteAsync(LearningAccess.Id(user), favoriteId, cancellationToken) ? Results.NoContent() : Results.NotFound());
        student.MapGet("/notes", (Guid? itemId, Guid? topicId, ClaimsPrincipal user, ITracking tracking, CancellationToken cancellationToken) =>
            tracking.NotesAsync(LearningAccess.Id(user), itemId, topicId, cancellationToken));
        student.MapPost("/notes", async (NoteRequest request, ClaimsPrincipal user, ITracking tracking, CancellationToken cancellationToken) =>
            await tracking.AddNoteAsync(LearningAccess.Id(user), request, cancellationToken) is { } view ? Results.Ok(view) : Results.NotFound());
        student.MapPut("/notes/{noteId:guid}", async (Guid noteId, NoteEditRequest request, ClaimsPrincipal user, ITracking tracking,
            CancellationToken cancellationToken) =>
            await tracking.EditNoteAsync(LearningAccess.Id(user), noteId, request, cancellationToken) is { } view ? Results.Ok(view) : Results.NotFound());
        student.MapDelete("/notes/{noteId:guid}", async (Guid noteId, ClaimsPrincipal user, ITracking tracking, CancellationToken cancellationToken) =>
            await tracking.RemoveNoteAsync(LearningAccess.Id(user), noteId, cancellationToken) ? Results.NoContent() : Results.NotFound());
        student.MapGet("/flagged", (ClaimsPrincipal user, ITracking tracking, CancellationToken cancellationToken) =>
            tracking.FlaggedAsync(LearningAccess.Id(user), cancellationToken));
        student.MapPut("/items/{itemId:guid}/rating", async (Guid itemId, RatingRequest request, ClaimsPrincipal user, ITracking tracking,
            CancellationToken cancellationToken) =>
            await tracking.RateAsync(LearningAccess.Id(user), itemId, request.Stars, cancellationToken) ? Results.NoContent() : Results.NotFound());

        // ADR-004 L1.9: "Verilerimi indir": everything maxöğren keeps about the student (KVKK m. 11).
        student.MapGet("/me/export", async (ClaimsPrincipal user, Learning.Infrastructure.LearningPrivacy privacy, CancellationToken cancellationToken) =>
            Results.Json(await privacy.ExportAsync(LearningAccess.Id(user), cancellationToken), contentType: "application/json",
                statusCode: StatusCodes.Status200OK));

        // ADR-004 L1.2: editors keep the topic packages and see which topics still lack content.
        var editor = app.MapGroup(Prefix + "/editor").RequireAuthorization(LearningPolicies.Manager);
        editor.MapGet("/lessons", (ITopicPackages packages, CancellationToken cancellationToken) => packages.ListLessonsAsync(cancellationToken));
        editor.MapGet("/lessons/{lessonId:guid}", async (Guid lessonId, ITopicPackages packages, CancellationToken cancellationToken) =>
            await packages.GetLessonAsync(lessonId, cancellationToken) is { } page ? Results.Ok(page) : Results.NotFound());
        editor.MapGet("/topics/{topicId:guid}", (Guid topicId, ITopicPackages packages, CancellationToken cancellationToken) =>
            packages.GetTopicAsync(topicId, cancellationToken));
        editor.MapPut("/topics/{topicId:guid}/package", (Guid topicId, SavePackageRequest request, ClaimsPrincipal user, ITopicPackages packages,
            CancellationToken cancellationToken) => packages.SaveAsync(topicId, request, LearningAccess.Id(user), cancellationToken));
        editor.MapPost("/topics/{topicId:guid}/package/publish", async (Guid topicId, PackageActionRequest request, ClaimsPrincipal user,
            ITopicPackages packages, CancellationToken cancellationToken) =>
            await packages.PublishAsync(topicId, request.Revision, LearningAccess.Id(user), cancellationToken) is { } view ? Results.Ok(view) : Results.NotFound());
        editor.MapPost("/topics/{topicId:guid}/package/unpublish", async (Guid topicId, PackageActionRequest request, ClaimsPrincipal user,
            ITopicPackages packages, CancellationToken cancellationToken) =>
            await packages.UnpublishAsync(topicId, request.Revision, LearningAccess.Id(user), cancellationToken) is { } view ? Results.Ok(view) : Results.NotFound());
    }
}
