using Content.Application;
using Content.Infrastructure;
using EduPlatform.Shared.Security.Services;

namespace Content.API;

/// <summary>
/// ADR-002 F5: the learning service's calls (service key, never through the gateway, which only forwards /api/content):
/// published versions without answers, and scoring on the server.
/// </summary>
public static class LearningEndpoints
{
    public const string Prefix = "/internal/content/v1";

    public static void MapLearningEndpoints(this IEndpointRouteBuilder app)
    {
        var learning = app.MapGroup(Prefix).AllowAnonymous().AddEndpointFilter(async (context, next) =>
            InternalServiceAuthentication.IsValid(context.HttpContext.Request, context.HttpContext.RequestServices.GetRequiredService<IConfiguration>())
                ? await next(context) : Results.Unauthorized());
        learning.MapGet("/items/{id:guid}/versions/{versionNo:int}", async (Guid id, int versionNo, IContentDelivery delivery, CancellationToken cancellationToken) =>
            await delivery.GetAsync(id, versionNo, cancellationToken) is { } item ? Results.Ok(item) : Results.NotFound());
        // ADR-004 L1.1: what a topic has (maxöğren's editors build topic packages from it) and signed addresses for a version's files.
        learning.MapGet("/topics/{topicId:guid}/items", (Guid topicId, IContentDelivery delivery, CancellationToken cancellationToken) =>
            delivery.ListTopicAsync(topicId, cancellationToken));
        // ADR-004 L4.3: "Öğretmeninden": the published items of the student's teachers on a topic.
        learning.MapPost("/teacher-items", async (TeacherTopicRequest request, IContentDelivery delivery, CancellationToken cancellationToken) =>
            request.TopicId == Guid.Empty || request.TeacherIds is not { Count: > 0 and <= ContentDelivery.MaxTeachers }
                ? Results.BadRequest(new { success = false, code = "Content.TeacherItems", message = $"Bir konu ve 1 ile {ContentDelivery.MaxTeachers} arasında öğretmen gönderin." })
                : Results.Ok(await delivery.ListTeacherTopicAsync(request.TopicId, request.TeacherIds, cancellationToken)));
        // ADR-004 L5.1: the outcomes of answered questions, for mastery and "Eksiklerim".
        learning.MapPost("/outcomes", async (ContentOutcomesRequest request, IContentDelivery delivery, CancellationToken cancellationToken) =>
            request.ContentIds is not { Count: > 0 and <= ContentDelivery.MaxOutcomeItems }
                ? Results.BadRequest(new { success = false, code = "Content.Outcomes", message = $"1 ile {ContentDelivery.MaxOutcomeItems} arasında içerik gönderin." })
                : Results.Ok(await delivery.OutcomesAsync(request.ContentIds, cancellationToken)));
        // ADR-004 L4.1: maxöğren closes a teacher's library when their package ends and opens it again when they buy one.
        learning.MapGet("/teacher-libraries", (TeacherLibraryRetention retention, CancellationToken cancellationToken) => retention.ListAsync(cancellationToken));
        learning.MapPost("/teacher-libraries/{ownerUserId:guid}/close", async (Guid ownerUserId, TeacherLibraryRetention retention, CancellationToken cancellationToken) =>
            Results.Ok(new { changed = await retention.SetOpenAsync(ownerUserId, false, cancellationToken) }));
        learning.MapPost("/teacher-libraries/{ownerUserId:guid}/reopen", async (Guid ownerUserId, TeacherLibraryRetention retention, CancellationToken cancellationToken) =>
            Results.Ok(new { changed = await retention.SetOpenAsync(ownerUserId, true, cancellationToken) }));
        learning.MapPost("/topics/summary", async (TopicSummaryRequest request, IContentDelivery delivery, CancellationToken cancellationToken) =>
            request.TopicIds is not { Count: > 0 and <= ContentDelivery.MaxSummaryTopics }
                ? Results.BadRequest(new { success = false, code = "Content.TopicSummary", message = $"1 ile {ContentDelivery.MaxSummaryTopics} arasında konu gönderin." })
                : Results.Ok(await delivery.SummarizeTopicsAsync(request.TopicIds, cancellationToken)));
        learning.MapGet("/items/{id:guid}/versions/{versionNo:int}/media", async (Guid id, int versionNo, IContentDelivery delivery, CancellationToken cancellationToken) =>
            await delivery.MediaAsync(id, versionNo, cancellationToken) is { } media ? Results.Ok(media) : Results.NotFound());
        learning.MapGet("/items/{id:guid}/versions/{versionNo:int}/solution", async (Guid id, int versionNo, IContentDelivery delivery, CancellationToken cancellationToken) =>
            await delivery.SolutionAsync(id, versionNo, cancellationToken) is { } solution ? Results.Ok(solution) : Results.NotFound());
        learning.MapPost("/score", async (ScoreRequest request, IContentDelivery delivery, CancellationToken cancellationToken) =>
            await delivery.ScoreAsync(request, cancellationToken) is { } score ? Results.Ok(score) : Results.NotFound());
    }
}
