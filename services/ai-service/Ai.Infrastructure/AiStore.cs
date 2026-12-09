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

    public async Task RecordAsync(AiUsageRecord record, CancellationToken cancellationToken)
    {
        db.Usage.Add(record);
        await db.SaveChangesAsync(cancellationToken);
    }
}
