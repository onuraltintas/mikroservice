using System.Text.Json;
using System.Text.Json.Serialization;
using Ai.Domain;
using Microsoft.Extensions.Logging;

namespace Ai.Application;

// ----- Jobs (ADR-005, A2): work handed over now and collected later -----

/// <param name="Priority">Live when a person is waiting; Batch (the default) for bulk work.</param>
/// <param name="CorrelationId">The caller's own reference; comes back with the job and in its event.</param>
public sealed record SubmitJobRequest(string UseKey, CompleteRequest? Request, JobPriority? Priority, string? CorrelationId);

public sealed record JobResponse(Guid Id, string UseKey, string CallerService, JobPriority Priority, JobStatus Status, string? CorrelationId, DateTimeOffset CreatedAt,
    DateTimeOffset? StartedAt, DateTimeOffset? FinishedAt, CompleteResponse? Result, string? ErrorCode, string? ErrorMessage);

public sealed record JobPage(IReadOnlyList<JobResponse> Items, int Queued, int Running);

/// <param name="Seconds">Null when this use has not run yet: there is nothing to estimate from.</param>
/// <param name="Hosting">Where the request would run first, if it ran now.</param>
public sealed record EstimateResponse(int QueueAhead, int? Seconds, decimal? Cost, string? Model, ProviderHosting? Hosting, int BasedOnCalls);

public sealed record UsageAverage(int Calls, double AverageMs, decimal AverageCost);

public interface IAiJobStore
{
    /// <summary>Adds the job, or returns the one already stored under the same caller and idempotency key.</summary>
    Task<AiJob> AddAsync(AiJob job, CancellationToken cancellationToken);
    Task<AiJob?> FindAsync(Guid id, CancellationToken cancellationToken);
    /// <summary>Marks the next queued job as running and returns it: live jobs first, then by age; batch jobs only when allowed.</summary>
    Task<AiJob?> ClaimNextAsync(bool allowBatch, DateTimeOffset now, CancellationToken cancellationToken);
    Task SaveAsync(CancellationToken cancellationToken);
    Task<IReadOnlyList<AiJob>> ListAsync(JobStatus? status, int take, CancellationToken cancellationToken);
    /// <summary>The caller's finished jobs after a moment, oldest first.</summary>
    Task<IReadOnlyList<AiJob>> FinishedAfterAsync(string callerService, DateTimeOffset after, int take, CancellationToken cancellationToken);
    Task<IReadOnlyList<AiJob>> UnpublishedAsync(int take, CancellationToken cancellationToken);
    Task<int> CountAsync(JobStatus status, CancellationToken cancellationToken);
    /// <summary>After a restart: jobs left running go back to the queue.</summary>
    Task<int> RequeueRunningAsync(CancellationToken cancellationToken);
    /// <summary>The last successful calls of a use on one model, for estimates.</summary>
    Task<UsageAverage> AverageAsync(string useKey, Guid modelId, int lastCalls, CancellationToken cancellationToken);
}

/// <summary>Tells the rest of the platform that a job finished (RabbitMQ when configured; otherwise callers poll the feed).</summary>
public interface IJobEvents
{
    Task PublishAsync(AiJob job, CancellationToken cancellationToken);
}

public sealed class NoJobEvents : IJobEvents
{
    public Task PublishAsync(AiJob job, CancellationToken cancellationToken) => Task.CompletedTask;
}

public interface IAiJobs
{
    Task<JobResponse> SubmitAsync(string callerService, SubmitJobRequest request, string? idempotencyKey, CancellationToken cancellationToken);
    Task<JobResponse> GetAsync(string? callerService, Guid id, CancellationToken cancellationToken);
    Task<IReadOnlyList<JobResponse>> FeedAsync(string callerService, DateTimeOffset? after, int take, CancellationToken cancellationToken);
    Task<JobPage> ListAsync(JobStatus? status, int take, CancellationToken cancellationToken);
    Task<JobResponse> CancelAsync(Guid id, CancellationToken cancellationToken);
    Task<EstimateResponse> EstimateAsync(string callerService, string useKey, CompleteRequest? request, CancellationToken cancellationToken);
    /// <summary>Runs one queued job to its end; false when nothing could be claimed.</summary>
    Task<bool> RunNextAsync(CancellationToken cancellationToken);
    /// <summary>Publishes the events of finished jobs that were not announced yet (a broker outage, a restart).</summary>
    Task<int> PublishPendingAsync(CancellationToken cancellationToken);
    Task<int> RecoverAsync(CancellationToken cancellationToken);
}

public sealed class AiJobs(IAiJobStore jobs, IAiStore store, IAiCompletions completions, IJobEvents events, LocalLoad load, AiOptions options, TimeProvider clock,
    ILogger<AiJobs> logger) : IAiJobs
{
    internal static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };

    public async Task<JobResponse> SubmitAsync(string callerService, SubmitJobRequest request, string? idempotencyKey, CancellationToken cancellationToken)
    {
        var use = await store.FindUseAsync((request.UseKey ?? "").Trim().ToLowerInvariant(), cancellationToken)
            ?? throw AiProblem.NotFound("Ai.UseUnknown", "Bu kullanım alanı kayıtlı değil.");
        if (!string.Equals(use.OwnerService, callerService, StringComparison.OrdinalIgnoreCase))
            throw AiProblem.Forbidden("Ai.UseOwner", "Bu kullanım alanı başka bir servise ait.");
        var body = request.Request ?? new CompleteRequest(null, null, null, null, null, null, null);
        // Refused at the door, not hours later in the queue.
        if ((body.DataClass ?? DataClass.D0) == DataClass.D3) throw AiProblem.Forbidden("Ai.DataClassD3", "Özel nitelikli veri (D3) hiçbir modele gönderilmez.");
        if ((body.DataClass ?? DataClass.D0) > use.DataClass)
            throw AiProblem.Forbidden("Ai.DataClassMismatch", $"Bu kullanım alanı en çok {use.DataClass} verisi taşır; istek {body.DataClass} bildirdi.");
        var job = AiJob.Queue(callerService, use.Key, request.Priority ?? JobPriority.Batch, JsonSerializer.Serialize(body, Json), idempotencyKey ?? "",
            request.CorrelationId, clock.GetUtcNow());
        return ToResponse(await jobs.AddAsync(job, cancellationToken));
    }

    public async Task<JobResponse> GetAsync(string? callerService, Guid id, CancellationToken cancellationToken)
    {
        var job = await jobs.FindAsync(id, cancellationToken);
        // Another service's job looks the same as a missing one.
        if (job is null || (callerService is not null && !string.Equals(job.CallerService, callerService, StringComparison.OrdinalIgnoreCase)))
            throw AiProblem.NotFound("Ai.JobUnknown", "İş bulunamadı.");
        return ToResponse(job);
    }

    public async Task<IReadOnlyList<JobResponse>> FeedAsync(string callerService, DateTimeOffset? after, int take, CancellationToken cancellationToken) =>
        (await jobs.FinishedAfterAsync(callerService, (after ?? DateTimeOffset.MinValue).ToUniversalTime(), Math.Clamp(take, 1, 200), cancellationToken)).Select(ToResponse).ToList();

    public async Task<JobPage> ListAsync(JobStatus? status, int take, CancellationToken cancellationToken) =>
        new((await jobs.ListAsync(status, Math.Clamp(take, 1, 200), cancellationToken)).Select(job => ToResponse(job) with { Result = null }).ToList(),
            await jobs.CountAsync(JobStatus.Queued, cancellationToken), await jobs.CountAsync(JobStatus.Running, cancellationToken));

    public async Task<JobResponse> CancelAsync(Guid id, CancellationToken cancellationToken)
    {
        var job = await jobs.FindAsync(id, cancellationToken) ?? throw AiProblem.NotFound("Ai.JobUnknown", "İş bulunamadı.");
        job.Cancel(clock.GetUtcNow());
        await jobs.SaveAsync(cancellationToken);
        await AnnounceAsync(job, cancellationToken);
        return ToResponse(job);
    }

    public async Task<EstimateResponse> EstimateAsync(string callerService, string useKey, CompleteRequest? request, CancellationToken cancellationToken)
    {
        var use = await store.FindUseAsync((useKey ?? "").Trim().ToLowerInvariant(), cancellationToken)
            ?? throw AiProblem.NotFound("Ai.UseUnknown", "Bu kullanım alanı kayıtlı değil.");
        if (!string.Equals(use.OwnerService, callerService, StringComparison.OrdinalIgnoreCase))
            throw AiProblem.Forbidden("Ai.UseOwner", "Bu kullanım alanı başka bir servise ait.");
        var models = await store.ModelsAsync(use.Models, cancellationToken);
        var settings = await store.SettingsAsync(cancellationToken) ?? AiSettings.Default(options.MonthlyApiBudget);
        var monthStart = CompletionEngine.MonthStart(clock.GetUtcNow());
        var budgetLeft = settings.MonthlyApiBudget > 0 && await store.ApiCostSinceAsync(monthStart, cancellationToken) < settings.MonthlyApiBudget;
        if (budgetLeft && use.MonthlyApiBudget is { } quota) budgetLeft = quota > 0 && await store.ApiCostSinceAsync(monthStart, use.Key, cancellationToken) < quota;
        // The same plan the engine would make now; a refusal (no model, budget spent) is the estimate's answer too.
        var plan = ModelRouter.Plan(use,
            new RouteRequest(request?.Route ?? use.DefaultRoute, request?.ModelId, request?.DataClass ?? DataClass.D0, request?.Images is { Count: > 0 },
                options.PersonalDataToCloud, budgetLeft, load.InFlight >= settings.LocalQueueLimit),
            [.. models.Select(item => new RouteCandidate(item.Model.Id, item.Provider.Hosting, item.Model.IsActive && item.Provider.IsActive, item.Model.Allowed, item.Model.Capabilities))]);
        var first = models.First(item => item.Model.Id == plan[0]);
        var average = await jobs.AverageAsync(use.Key, first.Model.Id, 50, cancellationToken);
        var ahead = await jobs.CountAsync(JobStatus.Queued, cancellationToken) + await jobs.CountAsync(JobStatus.Running, cancellationToken);
        if (average.Calls == 0) return new EstimateResponse(ahead, null, null, first.Model.Name, first.Provider.Hosting, 0);
        // Jobs ahead run side by side, JobConcurrency at a time.
        var waiting = ahead * average.AverageMs / Math.Max(1, settings.JobConcurrency);
        return new EstimateResponse(ahead, (int)Math.Ceiling((waiting + average.AverageMs) / 1000d), Math.Round(average.AverageCost, 4), first.Model.Name,
            first.Provider.Hosting, average.Calls);
    }

    public async Task<bool> RunNextAsync(CancellationToken cancellationToken)
    {
        var settings = await store.SettingsAsync(cancellationToken) ?? AiSettings.Default(options.MonthlyApiBudget);
        // Decision 7: batch work waits while our own server is busy with live requests.
        var job = await jobs.ClaimNextAsync(load.InFlight < settings.LocalQueueLimit, clock.GetUtcNow(), cancellationToken);
        if (job is null) return false;
        try
        {
            var request = JsonSerializer.Deserialize<CompleteRequest>(job.RequestJson, Json) ?? new CompleteRequest(null, null, null, null, null, null, null);
            var result = await completions.CompleteAsync(job.CallerService, job.UseKey, request, job.Id.ToString("N"), cancellationToken);
            job.Complete(JsonSerializer.Serialize(result, Json), clock.GetUtcNow());
        }
        catch (AiProblem problem)
        {
            job.Fail(problem.Code, problem.Message, clock.GetUtcNow());
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // The service is stopping: the job goes back to the queue and runs again after the restart.
            job.Requeue();
            await jobs.SaveAsync(CancellationToken.None);
            throw;
        }
        catch (Exception exception)
        {
            logger.LogError(exception, "AI job {Job} for {Use} failed unexpectedly", job.Id, job.UseKey);
            job.Fail("Ai.JobError", "İş beklenmeyen bir hatayla durdu.", clock.GetUtcNow());
        }
        await jobs.SaveAsync(cancellationToken);
        await AnnounceAsync(job, cancellationToken);
        return true;
    }

    public async Task<int> PublishPendingAsync(CancellationToken cancellationToken)
    {
        var pending = await jobs.UnpublishedAsync(50, cancellationToken);
        var published = 0;
        foreach (var job in pending)
            if (await AnnounceAsync(job, cancellationToken)) published++;
        return published;
    }

    public Task<int> RecoverAsync(CancellationToken cancellationToken) => jobs.RequeueRunningAsync(cancellationToken);

    private async Task<bool> AnnounceAsync(AiJob job, CancellationToken cancellationToken)
    {
        try
        {
            await events.PublishAsync(job, cancellationToken);
            job.EventPublished(clock.GetUtcNow());
            await jobs.SaveAsync(cancellationToken);
            return true;
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // The job itself is done and readable; the event is sent again by PublishPendingAsync.
            logger.LogWarning(exception, "The event of AI job {Job} could not be published; it will be retried", job.Id);
            return false;
        }
    }

    internal static JobResponse ToResponse(AiJob job) =>
        new(job.Id, job.UseKey, job.CallerService, job.Priority, job.Status, job.CorrelationId, job.CreatedAt, job.StartedAt, job.FinishedAt,
            job.ResultJson is null ? null : JsonSerializer.Deserialize<CompleteResponse>(job.ResultJson, Json), job.ErrorCode, job.ErrorMessage);
}
