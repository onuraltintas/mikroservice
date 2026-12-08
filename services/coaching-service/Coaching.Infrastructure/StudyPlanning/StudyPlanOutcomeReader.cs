using EduPlatform.Shared.Curriculum;
using Coaching.Application.StudyPlanning;
using Coaching.Domain.Entities;
using Coaching.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace Coaching.Infrastructure.StudyPlanning;

internal static class StudyPlanOutcomeReader
{
    /// <summary>
    /// The outcomes linked to these tasks, in their programme order. ADR-003 B3.4c: the outcomes and estimates are the curriculum
    /// service's; a link whose outcome or estimate it no longer has is left out, as before.
    /// </summary>
    /// <param name="keepAll">Plan views and the personal data export: every link is the student's data, so links the curriculum service
    /// cannot name (or no client, or the service down) keep their snapshots, with estimate number 0.</param>
    internal static async Task<ILookup<Guid, StudyTaskOutcomeView>> ReadAsync(CoachingDbContext db, ICurriculumClient? curriculum, Guid[] taskIds,
        CancellationToken ct, bool keepAll = false)
    {
        var links = await db.Set<StudyPlanTaskOutcome>().AsNoTracking().Where(x => Enumerable.Contains(taskIds, x.TaskId)).ToArrayAsync(ct);
        if (links.Length == 0) return Array.Empty<(Guid TaskId, StudyTaskOutcomeView View)>().ToLookup(x => x.TaskId, x => x.View);
        CurriculumOutcomeDetails details;
        try
        {
            details = curriculum is null && keepAll ? new([], [])
                : await (curriculum ?? throw new InvalidOperationException("The curriculum client is not registered."))
                    .ResolveOutcomesAsync(links.Select(x => x.OutcomeId), links.Select(x => x.EstimateId), ct);
        }
        catch (CurriculumUnavailableException) when (keepAll) { details = new([], []); }
        var outcomes = details.Outcomes.ToDictionary(x => x.Id);
        var estimates = details.Estimates.ToDictionary(x => x.Id);
        if (keepAll)
            return links.OrderBy(x => outcomes.TryGetValue(x.OutcomeId, out var o) ? o.DisplayOrder : int.MaxValue).ThenBy(x => x.OutcomeId)
                .Select(x => (x.TaskId, View: new StudyTaskOutcomeView(x.OutcomeId, x.CodeSnapshot ?? outcomes.GetValueOrDefault(x.OutcomeId)?.Code ?? "",
                    x.NameSnapshot ?? outcomes.GetValueOrDefault(x.OutcomeId)?.Name ?? "", x.EstimateId, estimates.GetValueOrDefault(x.EstimateId)?.Number ?? 0,
                    x.AllocatedMinutes, x.Origin)))
                .ToLookup(x => x.TaskId, x => x.View);
        return links.Where(x => outcomes.ContainsKey(x.OutcomeId) && estimates.ContainsKey(x.EstimateId))
            .OrderBy(x => outcomes[x.OutcomeId].DisplayOrder)
            .Select(x => (x.TaskId, View: new StudyTaskOutcomeView(x.OutcomeId, x.CodeSnapshot ?? outcomes[x.OutcomeId].Code,
                x.NameSnapshot ?? outcomes[x.OutcomeId].Name, x.EstimateId, estimates[x.EstimateId].Number, x.AllocatedMinutes, x.Origin)))
            .ToLookup(x => x.TaskId, x => x.View);
    }
}
