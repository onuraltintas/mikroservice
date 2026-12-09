using Content.Application;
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
        learning.MapPost("/score", async (ScoreRequest request, IContentDelivery delivery, CancellationToken cancellationToken) =>
            await delivery.ScoreAsync(request, cancellationToken) is { } score ? Results.Ok(score) : Results.NotFound());
    }
}
