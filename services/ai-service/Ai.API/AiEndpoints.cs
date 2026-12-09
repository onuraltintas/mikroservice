using System.Diagnostics;
using System.Security.Claims;
using Ai.Application;
using Ai.Domain;

namespace Ai.API;

public static class AiPolicies
{
    /// <summary>The system admin: providers, keys, models, routing, usage.</summary>
    public const string Admin = "AiAdmin";
    /// <summary>The system admin and the content roles (the "editor"): prompts.</summary>
    public const string Prompts = "AiPrompts";
}

/// <summary>ADR-005: who may do what in the "Yapay Zekâ" section of the panel.</summary>
public static class AiAccess
{
    public const string Manage = "Permissions.Ai.Manage";
    public const string PromptsPermission = "Permissions.Ai.Prompts";
    public const string Usage = "Permissions.Ai.Usage";
    /// <summary>The content roles are the editors (decision 09.12.2026).</summary>
    public static readonly string[] ContentRoles = ["Permissions.Content.Author", "Permissions.Content.Review", "Permissions.Content.Publish"];

    public static bool HasUser(ClaimsPrincipal user) => UserId(user) is not null;

    public static Guid? UserId(ClaimsPrincipal user) => Guid.TryParse(user.FindFirstValue("sub"), out var id) && id != Guid.Empty ? id : null;

    public static bool IsAdmin(ClaimsPrincipal user) => user.IsInRole("SystemAdmin");

    public static bool CanEditPrompts(ClaimsPrincipal user) =>
        IsAdmin(user) || user.HasClaim("permission", PromptsPermission) || ContentRoles.Any(permission => user.HasClaim("permission", permission));

    public static bool CanSeeUsage(ClaimsPrincipal user) => IsAdmin(user) || user.HasClaim("permission", Usage);
}

/// <summary>The management API for the panel (/api/ai/v1) and the internal API for services (/internal/ai/v1).</summary>
public static class AiEndpoints
{
    public const string Prefix = "/api/ai/v1";
    public const string InternalPrefix = "/internal/ai/v1";
    public const string CallerHeader = "X-Caller-Service";

    /// <param name="isInternalCall">True when the request carries the shared internal service key.</param>
    public static void MapAiEndpoints(this WebApplication app, Func<HttpRequest, bool> isInternalCall)
    {
        var admin = app.MapGroup(Prefix).RequireAuthorization(AiPolicies.Admin).AddEndpointFilter(ProblemFilter);
        var prompts = app.MapGroup(Prefix).RequireAuthorization(AiPolicies.Prompts).AddEndpointFilter(ProblemFilter);

        prompts.MapGet("/me", (ClaimsPrincipal user) => Results.Ok(new
        {
            canManage = AiAccess.IsAdmin(user), canEditPrompts = AiAccess.CanEditPrompts(user), canPublishPrompts = AiAccess.IsAdmin(user),
            // An editor publishes too, but only a draft that passed its evaluation (the server checks at publish).
            canPublishMeasured = AiAccess.CanEditPrompts(user),
            canSeeUsage = AiAccess.CanSeeUsage(user)
        }));

        admin.MapGet("/providers", (IAiManagement management, CancellationToken cancellationToken) => management.ListProvidersAsync(cancellationToken));
        admin.MapPost("/providers", async (ProviderRequest request, IAiManagement management, CancellationToken cancellationToken) =>
        {
            var provider = await management.CreateProviderAsync(request, cancellationToken);
            return Results.Created($"{Prefix}/providers/{provider.Id}", provider);
        });
        admin.MapPut("/providers/{id:guid}", (Guid id, ProviderRequest request, IAiManagement management, CancellationToken cancellationToken) =>
            management.UpdateProviderAsync(id, request, cancellationToken));

        admin.MapGet("/models", (IAiManagement management, CancellationToken cancellationToken) => management.ListModelsAsync(cancellationToken));
        admin.MapPost("/models", async (ModelRequest request, IAiManagement management, CancellationToken cancellationToken) =>
        {
            var model = await management.CreateModelAsync(request, cancellationToken);
            return Results.Created($"{Prefix}/models/{model.Id}", model);
        });
        admin.MapPut("/models/{id:guid}", (Guid id, ModelRequest request, IAiManagement management, CancellationToken cancellationToken) =>
            management.UpdateModelAsync(id, request, cancellationToken));
        admin.MapPost("/models/{id:guid}/test", (Guid id, IAiManagement management, CancellationToken cancellationToken) =>
            management.TestModelAsync(id, cancellationToken));

        prompts.MapGet("/uses", (IAiManagement management, CancellationToken cancellationToken) => management.ListUsesAsync(cancellationToken));
        admin.MapPost("/uses", async (CreateUseRequest request, IAiManagement management, CancellationToken cancellationToken) =>
        {
            var use = await management.CreateUseAsync(request, cancellationToken);
            return Results.Created($"{Prefix}/uses/{use.Id}", use);
        });
        admin.MapPut("/uses/{id:guid}", (Guid id, ConfigureUseRequest request, IAiManagement management, CancellationToken cancellationToken) =>
            management.ConfigureUseAsync(id, request, cancellationToken));

        prompts.MapGet("/uses/{id:guid}/prompts", (Guid id, IAiManagement management, CancellationToken cancellationToken) =>
            management.ListPromptsAsync(id, cancellationToken));
        prompts.MapPut("/uses/{id:guid}/prompts/draft", async (Guid id, PromptRequest request, ClaimsPrincipal user, IAiManagement management, IAiEvals evals, CancellationToken cancellationToken) =>
        {
            await evals.EnsureMayEditAsync(id, AiAccess.IsAdmin(user), cancellationToken);
            return await management.SaveDraftAsync(id, request, AiAccess.UserId(user), cancellationToken);
        });
        // ADR-005 decision 8: the admin always publishes and rolls back; an editor publishes a draft whose current text passed every example.
        prompts.MapPost("/uses/{id:guid}/prompts/{version:int}/publish", async (Guid id, int version, ClaimsPrincipal user, IAiManagement management, IAiEvals evals, CancellationToken cancellationToken) =>
        {
            await evals.EnsureMayPublishAsync(id, version, AiAccess.IsAdmin(user), cancellationToken);
            return await management.PublishAsync(id, version, AiAccess.UserId(user), cancellationToken);
        });

        // Evaluation: the examples a prompt must handle, and a run of one version over them.
        prompts.MapGet("/uses/{id:guid}/eval-cases", (Guid id, IAiEvals evals, CancellationToken cancellationToken) => evals.ListAsync(id, cancellationToken));
        prompts.MapPost("/uses/{id:guid}/eval-cases", async (Guid id, EvalCaseRequest request, ClaimsPrincipal user, IAiEvals evals, CancellationToken cancellationToken) =>
        {
            await evals.EnsureMayEditAsync(id, AiAccess.IsAdmin(user), cancellationToken);
            return await evals.SaveAsync(id, null, request, cancellationToken);
        });
        prompts.MapPut("/uses/{id:guid}/eval-cases/{caseId:guid}", async (Guid id, Guid caseId, EvalCaseRequest request, ClaimsPrincipal user, IAiEvals evals, CancellationToken cancellationToken) =>
        {
            await evals.EnsureMayEditAsync(id, AiAccess.IsAdmin(user), cancellationToken);
            return await evals.SaveAsync(id, caseId, request, cancellationToken);
        });
        prompts.MapDelete("/uses/{id:guid}/eval-cases/{caseId:guid}", async (Guid id, Guid caseId, ClaimsPrincipal user, IAiEvals evals, CancellationToken cancellationToken) =>
        {
            await evals.EnsureMayEditAsync(id, AiAccess.IsAdmin(user), cancellationToken);
            await evals.DeleteAsync(id, caseId, cancellationToken);
            return Results.NoContent();
        });
        prompts.MapPost("/uses/{id:guid}/prompts/{version:int}/evaluate", (Guid id, int version, ClaimsPrincipal user, IAiEvals evals, CancellationToken cancellationToken) =>
            evals.RunAsync(id, version, AiAccess.UserId(user), cancellationToken));
        prompts.MapGet("/uses/{id:guid}/prompts/{version:int}/evaluation", async (Guid id, int version, IAiEvals evals, CancellationToken cancellationToken) =>
            await evals.LatestAsync(id, version, cancellationToken) is { } run ? Results.Ok(run) : Results.NoContent());

        prompts.MapGet("/uses/{id:guid}/models", (Guid id, IAiManagement management, CancellationToken cancellationToken) => management.UseModelsAsync(id, cancellationToken));
        prompts.MapGet("/uses/{id:guid}/export", (Guid id, IAiManagement management, CancellationToken cancellationToken) => management.ExportAsync(id, cancellationToken));
        admin.MapPost("/uses/import", (UseExport file, ClaimsPrincipal user, IAiManagement management, CancellationToken cancellationToken) =>
            management.ImportAsync(file, AiAccess.UserId(user), cancellationToken));

        // The queue: what waits, what runs, what finished.
        admin.MapGet("/jobs", (JobStatus? status, int? take, IAiJobs jobs, CancellationToken cancellationToken) => jobs.ListAsync(status, take ?? 50, cancellationToken));
        admin.MapPost("/jobs/{id:guid}/cancel", (Guid id, IAiJobs jobs, CancellationToken cancellationToken) => jobs.CancelAsync(id, cancellationToken));

        // Budget, the local server's limit and the worker's pace (ADR-005 decisions 7 and 12).
        admin.MapGet("/workers", (IAiWorkers workers, CancellationToken cancellationToken) => workers.StatusAsync(cancellationToken));
        admin.MapGet("/settings", (IAiManagement management, CancellationToken cancellationToken) => management.SettingsAsync(cancellationToken));
        admin.MapPut("/settings", (SettingsRequest request, ClaimsPrincipal user, IAiManagement management, CancellationToken cancellationToken) =>
            management.UpdateSettingsAsync(request, AiAccess.UserId(user), cancellationToken));

        admin.MapGet("/usage", (DateTimeOffset? from, DateTimeOffset? to, IAiManagement management, TimeProvider clock, CancellationToken cancellationToken) =>
        {
            var end = to ?? clock.GetUtcNow();
            var start = from ?? CompletionEngine.MonthStart(end);
            if (start >= end || end - start > TimeSpan.FromDays(400))
                throw AiProblem.Invalid("Ai.UsageRange", "Tarih aralığı geçersiz (en çok 400 gün).");
            return management.UsageAsync(start.ToUniversalTime(), end.ToUniversalTime(), cancellationToken);
        });

        // ----- Internal API: other services, with the shared key; never routed by the gateway. -----
        var services = app.MapGroup(InternalPrefix).AllowAnonymous().AddEndpointFilter(ProblemFilter).AddEndpointFilter(async (context, next) =>
        {
            if (!isInternalCall(context.HttpContext.Request)) return Results.Unauthorized();
            return CallerOf(context.HttpContext.Request) is null
                ? Problem(AiProblem.Invalid("Ai.CallerMissing", $"{CallerHeader} başlığı gerekli."))
                : await next(context);
        });

        services.MapPost("/uses/{useKey}/complete", (string useKey, CompleteRequest request, HttpRequest http, IAiCompletions completions, CancellationToken cancellationToken) =>
            completions.CompleteAsync(CallerOf(http)!, useKey, request, Activity.Current?.TraceId.ToString(), cancellationToken));
        services.MapPost("/uses/{useKey}/estimate", (string useKey, CompleteRequest? request, HttpRequest http, IAiJobs jobs, CancellationToken cancellationToken) =>
            jobs.EstimateAsync(CallerOf(http)!, useKey, request, cancellationToken));
        // Work handed over now and collected later: 202 with the job; the same Idempotency-Key returns the same job.
        services.MapPost("/jobs", async (SubmitJobRequest request, HttpRequest http, IAiJobs jobs, CancellationToken cancellationToken) =>
        {
            var job = await jobs.SubmitAsync(CallerOf(http)!, request, http.Headers["Idempotency-Key"].ToString(), cancellationToken);
            return Results.Accepted($"{InternalPrefix}/jobs/{job.Id}", job);
        });
        services.MapGet("/jobs/{id:guid}", (Guid id, HttpRequest http, IAiJobs jobs, CancellationToken cancellationToken) => jobs.GetAsync(CallerOf(http)!, id, cancellationToken));
        // The caller's finished jobs after a moment, oldest first: the feed a service reads when it does not listen to the events.
        services.MapGet("/jobs", (DateTimeOffset? after, int? take, HttpRequest http, IAiJobs jobs, CancellationToken cancellationToken) =>
            jobs.FeedAsync(CallerOf(http)!, after, take ?? 50, cancellationToken));
        services.MapPost("/verify/blind-solve", (BlindSolveRequest request, HttpRequest http, IAiVerifiers verifiers, CancellationToken cancellationToken) =>
            verifiers.BlindSolveAsync(CallerOf(http)!, request, Activity.Current?.TraceId.ToString(), cancellationToken));
        services.MapPost("/verify/grounding", (GroundingRequest request, HttpRequest http, IAiVerifiers verifiers, CancellationToken cancellationToken) =>
            verifiers.GroundingAsync(CallerOf(http)!, request, Activity.Current?.TraceId.ToString(), cancellationToken));
        // A3: Turkish embeddings and source search, the index's documents, document conversion, speech (workers on our own server).
        services.MapPost("/embeddings", (EmbeddingsRequest request, IAiWorkers workers, CancellationToken cancellationToken) => workers.EmbedAsync(request, cancellationToken));
        services.MapPost("/search", (SearchRequest request, IAiWorkers workers, CancellationToken cancellationToken) => workers.SearchAsync(request, cancellationToken));
        services.MapGet("/index/documents", (IAiWorkers workers, CancellationToken cancellationToken) => workers.IndexedAsync(cancellationToken));
        services.MapPut("/index/documents/{documentId}", (string documentId, IndexDocumentRequest request, IAiWorkers workers, CancellationToken cancellationToken) =>
            workers.IndexAsync(documentId, request, cancellationToken));
        services.MapDelete("/index/documents/{documentId}", async (string documentId, IAiWorkers workers, CancellationToken cancellationToken) =>
        {
            await workers.RemoveAsync(documentId, cancellationToken);
            return Results.NoContent();
        });
        services.MapPost("/convert", async (IFormFile file, IAiWorkers workers, CancellationToken cancellationToken) =>
        {
            await using var stream = file.OpenReadStream();
            return Results.Ok(await workers.ConvertAsync(stream, file.FileName, file.ContentType, cancellationToken));
        }).DisableAntiforgery();
        services.MapPost("/speech", async (SpeechRequest request, IAiWorkers workers, CancellationToken cancellationToken) =>
            Results.File(await workers.SpeakAsync(request, cancellationToken), "audio/mpeg"));
        // Groundwork for A4: nobody sends a student's words here until the legal package is in place.
        services.MapPost("/moderate", (ModerationRequest request, HttpRequest http, IAiModeration moderation, CancellationToken cancellationToken) =>
            moderation.CheckAsync(CallerOf(http)!, request, Activity.Current?.TraceId.ToString(), cancellationToken));
        services.MapPut("/uses/{useKey}/contract", (string useKey, DeclareContractRequest request, HttpRequest http, IAiManagement management, CancellationToken cancellationToken) =>
            management.DeclareContractAsync(CallerOf(http)!, useKey, request.RequiredPaths ?? [], cancellationToken));
    }

    /// <summary>A safety net under the endpoint filters: a refusal thrown anywhere in the pipeline still answers as problem+json.</summary>
    public static void UseAiProblems(this WebApplication app) => app.Use(async (context, next) =>
    {
        try
        {
            await next(context);
        }
        catch (AiProblem problem) when (!context.Response.HasStarted)
        {
            await Problem(problem).ExecuteAsync(context);
        }
    });

    private static string? CallerOf(HttpRequest request)
    {
        var caller = request.Headers[CallerHeader].ToString().Trim().ToLowerInvariant();
        return caller.Length is > 0 and <= 60 ? caller : null;
    }

    /// <summary>Turns a refusal into problem+json with its stable code and the status ADR-005 names.</summary>
    private static async ValueTask<object?> ProblemFilter(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        try
        {
            return await next(context);
        }
        catch (AiProblem problem)
        {
            return Problem(problem);
        }
    }

    private static IResult Problem(AiProblem problem) => Results.Problem(detail: problem.Message, statusCode: problem.Status,
        title: problem.Status switch { 403 => "Forbidden", 404 => "Not Found", 409 => "Conflict", 429 => "Too Many Requests", 502 => "Bad Gateway", 503 => "Service Unavailable", _ => "Bad Request" },
        type: "https://eduplatform.dev/problems/ai", extensions: new Dictionary<string, object?> { ["code"] = problem.Code });
}
