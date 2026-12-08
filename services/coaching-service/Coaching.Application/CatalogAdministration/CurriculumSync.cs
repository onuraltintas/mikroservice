namespace Coaching.Application.CatalogAdministration;

/// <summary>One change set of the curriculum service's feed (GET /internal/curriculum/v1/change-sets?after=n).</summary>
public sealed record CurriculumChangeSetItem(long Sequence, DateTime PublishedAt, string Summary, string Payload);

/// <summary>The curriculum service's change sets after a sequence number, in order (at most one page).</summary>
public interface ICurriculumChangeFeed
{
    Task<IReadOnlyList<CurriculumChangeSetItem>> ListAfterAsync(long afterSequence, CancellationToken cancellationToken);
}

public sealed record CurriculumSyncStartRequest(long Sequence);

public sealed record CurriculumSyncEntryResponse(long Sequence, string Kind, DateTime RecordedAt, Guid? RecordedBy, int Upserted, int Deleted, string Summary);

/// <param name="AppliedSequence">The last change set Koçluk's copy holds; null before the start.</param>
public sealed record CurriculumSyncStatus(bool Enabled, long? AppliedSequence, IReadOnlyList<CurriculumSyncEntryResponse> Recent);

public sealed record CurriculumSyncApplyResult(int Applied, long? AppliedSequence);

/// <summary>
/// ADR-003, step 4c: who edits the curriculum now. While the change feed is applied (Curriculum:Sync:Enabled and an admin has
/// started it), the curriculum service does, and Koçluk's curriculum write endpoints answer 409. Turning the feed off (the
/// rollback) gives the editing back to Koçluk. Koçluk's own fields (topic minutes, yield weight, exam sessions, duration
/// estimates) are edited in Koçluk either way.
/// </summary>
public interface ICurriculumOwnership
{
    Task<bool> CurriculumServiceOwnsAsync(CancellationToken cancellationToken);
}
