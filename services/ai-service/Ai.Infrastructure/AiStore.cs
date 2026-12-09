using Ai.Application;
using Ai.Domain;
using Microsoft.EntityFrameworkCore;

namespace Ai.Infrastructure;

/// <summary>What the completion engine reads and writes.</summary>
public sealed class AiStore(AiDbContext db) : IAiStore
{
    public Task<AiUse?> FindUseAsync(string key, CancellationToken cancellationToken) =>
        db.Uses.AsNoTracking().FirstOrDefaultAsync(item => item.Key == key, cancellationToken);

    public Task<AiPromptVersion?> PublishedPromptAsync(Guid useId, CancellationToken cancellationToken) =>
        db.Prompts.AsNoTracking().FirstOrDefaultAsync(item => item.UseId == useId && item.Status == PromptStatus.Published, cancellationToken);

    public async Task<IReadOnlyList<ModelWithProvider>> ModelsAsync(IReadOnlyList<Guid> modelIds, CancellationToken cancellationToken)
    {
        if (modelIds.Count == 0) return [];
        var models = await db.Models.AsNoTracking().Where(item => modelIds.Contains(item.Id)).ToListAsync(cancellationToken);
        var providerIds = models.Select(item => item.ProviderId).Distinct().ToList();
        var providers = await db.Providers.AsNoTracking().Where(item => providerIds.Contains(item.Id)).ToDictionaryAsync(item => item.Id, cancellationToken);
        return models.Where(item => providers.ContainsKey(item.ProviderId)).Select(item => new ModelWithProvider(item, providers[item.ProviderId])).ToList();
    }

    public async Task<decimal> ApiCostSinceAsync(DateTimeOffset from, CancellationToken cancellationToken) =>
        await db.Usage.AsNoTracking().Where(item => item.At >= from && item.Hosting == ProviderHosting.Cloud).SumAsync(item => (decimal?)item.Cost, cancellationToken) ?? 0m;

    public async Task<decimal> ApiCostSinceAsync(DateTimeOffset from, string useKey, CancellationToken cancellationToken) =>
        await db.Usage.AsNoTracking().Where(item => item.At >= from && item.UseKey == useKey && item.Hosting == ProviderHosting.Cloud)
            .SumAsync(item => (decimal?)item.Cost, cancellationToken) ?? 0m;

    public Task<AiSettings?> SettingsAsync(CancellationToken cancellationToken) => db.Settings.AsNoTracking().FirstOrDefaultAsync(cancellationToken);

    public async Task RecordAsync(AiUsageRecord record, CancellationToken cancellationToken)
    {
        db.Usage.Add(record);
        await db.SaveChangesAsync(cancellationToken);
    }
}

/// <summary>The job queue in PostgreSQL. A job is claimed with one conditional update, so two workers never run the same one.</summary>
public sealed class AiJobStore(AiDbContext db) : IAiJobStore
{
    public async Task<AiJob> AddAsync(AiJob job, CancellationToken cancellationToken)
    {
        var existing = await db.Jobs.FirstOrDefaultAsync(item => item.CallerService == job.CallerService && item.IdempotencyKey == job.IdempotencyKey, cancellationToken);
        if (existing is not null) return existing;
        db.Jobs.Add(job);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
            return job;
        }
        catch (DbUpdateException exception) when (exception.InnerException is Npgsql.PostgresException { SqlState: Npgsql.PostgresErrorCodes.UniqueViolation })
        {
            // The same key arrived twice at once: the other request won.
            db.Entry(job).State = EntityState.Detached;
            return await db.Jobs.FirstAsync(item => item.CallerService == job.CallerService && item.IdempotencyKey == job.IdempotencyKey, cancellationToken);
        }
    }

    public Task<AiJob?> FindAsync(Guid id, CancellationToken cancellationToken) => db.Jobs.FirstOrDefaultAsync(item => item.Id == id, cancellationToken);

    public async Task<AiJob?> ClaimNextAsync(bool allowBatch, DateTimeOffset now, CancellationToken cancellationToken)
    {
        for (var attempt = 0; attempt < 5; attempt++)
        {
            var query = db.Jobs.AsNoTracking().Where(item => item.Status == JobStatus.Queued);
            if (!allowBatch) query = query.Where(item => item.Priority == JobPriority.Live);
            // Live before Batch: the enum is stored as text, so the order is spelled out.
            var next = await query.OrderBy(item => item.Priority == JobPriority.Live ? 0 : 1).ThenBy(item => item.CreatedAt).Select(item => (Guid?)item.Id)
                .FirstOrDefaultAsync(cancellationToken);
            if (next is not { } id) return null;
            var claimed = await db.Jobs.Where(item => item.Id == id && item.Status == JobStatus.Queued)
                .ExecuteUpdateAsync(set => set.SetProperty(item => item.Status, JobStatus.Running).SetProperty(item => item.StartedAt, (DateTimeOffset?)now), cancellationToken);
            if (claimed == 1) return await db.Jobs.FirstAsync(item => item.Id == id, cancellationToken);
        }
        return null;
    }

    public Task SaveAsync(CancellationToken cancellationToken) => db.SaveChangesAsync(cancellationToken);

    public async Task<IReadOnlyList<AiJob>> ListAsync(JobStatus? status, int take, CancellationToken cancellationToken)
    {
        var query = db.Jobs.AsNoTracking();
        if (status is { } wanted) query = query.Where(item => item.Status == wanted);
        return await query.OrderByDescending(item => item.CreatedAt).Take(take).ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<AiJob>> FinishedAfterAsync(string callerService, DateTimeOffset after, int take, CancellationToken cancellationToken) =>
        await db.Jobs.AsNoTracking().Where(item => item.CallerService == callerService && item.FinishedAt != null && item.FinishedAt > after)
            .OrderBy(item => item.FinishedAt).ThenBy(item => item.Id).Take(take).ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<AiJob>> UnpublishedAsync(int take, CancellationToken cancellationToken) =>
        await db.Jobs.Where(item => item.FinishedAt != null && item.EventPublishedAt == null).OrderBy(item => item.FinishedAt).Take(take).ToListAsync(cancellationToken);

    public Task<int> CountAsync(JobStatus status, CancellationToken cancellationToken) => db.Jobs.CountAsync(item => item.Status == status, cancellationToken);

    public Task<int> RequeueRunningAsync(CancellationToken cancellationToken) =>
        db.Jobs.Where(item => item.Status == JobStatus.Running)
            .ExecuteUpdateAsync(set => set.SetProperty(item => item.Status, JobStatus.Queued).SetProperty(item => item.StartedAt, (DateTimeOffset?)null), cancellationToken);

    public async Task<UsageAverage> AverageAsync(string useKey, Guid modelId, int lastCalls, CancellationToken cancellationToken)
    {
        var last = await db.Usage.AsNoTracking().Where(item => item.UseKey == useKey && item.ModelId == modelId && item.Outcome == UsageOutcome.Ok)
            .OrderByDescending(item => item.At).Take(lastCalls).Select(item => new { item.DurationMs, item.Cost }).ToListAsync(cancellationToken);
        return last.Count == 0 ? new UsageAverage(0, 0, 0) : new UsageAverage(last.Count, last.Average(item => item.DurationMs), last.Average(item => item.Cost));
    }
}

public sealed class AiEvalStore(AiDbContext db) : IAiEvalStore
{
    public Task<AiUse?> FindUseAsync(Guid useId, CancellationToken cancellationToken) => db.Uses.AsNoTracking().FirstOrDefaultAsync(item => item.Id == useId, cancellationToken);

    public Task<AiPromptVersion?> FindPromptAsync(Guid useId, int version, CancellationToken cancellationToken) =>
        db.Prompts.AsNoTracking().FirstOrDefaultAsync(item => item.UseId == useId && item.Version == version, cancellationToken);

    public async Task<IReadOnlyList<AiEvalCase>> CasesAsync(Guid useId, CancellationToken cancellationToken) =>
        await db.EvalCases.AsNoTracking().Where(item => item.UseId == useId).OrderBy(item => item.CreatedAt).ToListAsync(cancellationToken);

    public Task<AiEvalCase?> FindCaseAsync(Guid useId, Guid caseId, CancellationToken cancellationToken) =>
        db.EvalCases.FirstOrDefaultAsync(item => item.UseId == useId && item.Id == caseId, cancellationToken);

    public void Add(AiEvalCase item) => db.EvalCases.Add(item);

    public void Remove(AiEvalCase item) => db.EvalCases.Remove(item);

    public void Add(AiEvalRun run) => db.EvalRuns.Add(run);

    public Task<AiEvalRun?> LatestRunAsync(Guid useId, int version, CancellationToken cancellationToken) =>
        db.EvalRuns.AsNoTracking().Where(item => item.UseId == useId && item.PromptVersion == version).OrderByDescending(item => item.At).FirstOrDefaultAsync(cancellationToken);

    public Task SaveAsync(CancellationToken cancellationToken) => db.SaveChangesAsync(cancellationToken);
}

public sealed class AiConversationStore(AiDbContext db) : IAiConversationStore
{
    public void Add(AiConversation conversation) => db.Conversations.Add(conversation);
    public void Add(AiConversationMessage message) => db.ConversationMessages.Add(message);
    public void Add(AiAlert alert) => db.Alerts.Add(alert);
    public void Add(AiAccessLogEntry entry) => db.AccessLog.Add(entry);
    public void Add(AiInstitutionSetting setting) => db.InstitutionSettings.Add(setting);
    public void Add(AiSettings settings) => db.Settings.Add(settings);

    public Task<AiConversation?> FindAsync(Guid id, CancellationToken cancellationToken) => db.Conversations.FirstOrDefaultAsync(item => item.Id == id, cancellationToken);

    public async Task<IReadOnlyList<AiConversationMessage>> MessagesAsync(Guid conversationId, int? last, CancellationToken cancellationToken)
    {
        var query = db.ConversationMessages.AsNoTracking().Where(item => item.ConversationId == conversationId);
        return last is { } count
            ? (await query.OrderByDescending(item => item.Order).Take(count).ToListAsync(cancellationToken)).OrderBy(item => item.Order).ToList()
            : await query.OrderBy(item => item.Order).ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<AiConversation>> ListAsync(bool? flagged, DateTimeOffset? before, int take, CancellationToken cancellationToken)
    {
        var query = db.Conversations.AsNoTracking();
        if (flagged is { } wanted) query = query.Where(item => item.Flagged == wanted);
        if (before is { } moment) query = query.Where(item => item.LastMessageAt < moment);
        return await query.OrderByDescending(item => item.LastMessageAt).Take(take).ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<AiConversation>> DueAsync(DateTimeOffset until, int take, CancellationToken cancellationToken) =>
        await db.Conversations.Where(item => item.DeleteAfter <= until).OrderBy(item => item.DeleteAfter).Take(take).ToListAsync(cancellationToken);

    public Task<int> CountAsync(DateTimeOffset? dueUntil, CancellationToken cancellationToken) =>
        dueUntil is { } until ? db.Conversations.CountAsync(item => item.DeleteAfter <= until, cancellationToken) : db.Conversations.CountAsync(cancellationToken);

    public async Task<IReadOnlyList<AiConversation>> OfSubjectAsync(Guid subjectUserId, CancellationToken cancellationToken) =>
        await db.Conversations.AsNoTracking().Where(item => item.SubjectUserId == subjectUserId).ToListAsync(cancellationToken);

    public async Task<int> DeleteAsync(IReadOnlyList<Guid> conversationIds, CancellationToken cancellationToken)
    {
        // Messages go by the cascade. The alert stays as a record that something was flagged, without a way back to the words.
        await db.Alerts.Where(item => item.ConversationId != null && conversationIds.Contains(item.ConversationId.Value))
            .ExecuteUpdateAsync(set => set.SetProperty(item => item.ConversationId, (Guid?)null).SetProperty(item => item.MessageId, (Guid?)null), cancellationToken);
        var deleted = await db.Conversations.Where(item => conversationIds.Contains(item.Id)).ExecuteDeleteAsync(cancellationToken);
        db.ChangeTracker.Clear();
        return deleted;
    }

    public async Task<IReadOnlyList<AiAlert>> AlertsAsync(bool? open, int take, CancellationToken cancellationToken)
    {
        var query = db.Alerts.AsNoTracking();
        if (open is true) query = query.Where(item => item.ReviewedAt == null);
        if (open is false) query = query.Where(item => item.ReviewedAt != null);
        return await query.OrderByDescending(item => item.At).Take(take).ToListAsync(cancellationToken);
    }

    public Task<AiAlert?> FindAlertAsync(Guid id, CancellationToken cancellationToken) => db.Alerts.FirstOrDefaultAsync(item => item.Id == id, cancellationToken);

    public Task<int> OpenAlertCountAsync(CancellationToken cancellationToken) => db.Alerts.CountAsync(item => item.ReviewedAt == null, cancellationToken);

    public async Task<IReadOnlyList<AiAlert>> UnmailedAlertsAsync(int take, CancellationToken cancellationToken) =>
        await db.Alerts.Where(item => item.EmailedAt == null).OrderBy(item => item.At).Take(take).ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<AiAccessLogEntry>> AccessLogAsync(int take, CancellationToken cancellationToken) =>
        await db.AccessLog.AsNoTracking().OrderByDescending(item => item.At).Take(take).ToListAsync(cancellationToken);

    public Task<AiInstitutionSetting?> InstitutionAsync(Guid institutionId, CancellationToken cancellationToken) =>
        db.InstitutionSettings.FirstOrDefaultAsync(item => item.InstitutionId == institutionId, cancellationToken);

    public async Task<IReadOnlyList<AiInstitutionSetting>> InstitutionsAsync(CancellationToken cancellationToken) =>
        await db.InstitutionSettings.AsNoTracking().OrderBy(item => item.Name).ToListAsync(cancellationToken);

    public Task<AiSettings?> SettingsForUpdateAsync(CancellationToken cancellationToken) => db.Settings.FirstOrDefaultAsync(cancellationToken);

    public Task<int> DeleteUsageBeforeAsync(DateTimeOffset before, CancellationToken cancellationToken) =>
        db.Usage.Where(item => item.At < before).ExecuteDeleteAsync(cancellationToken);

    public Task SaveAsync(CancellationToken cancellationToken) => db.SaveChangesAsync(cancellationToken);
}
