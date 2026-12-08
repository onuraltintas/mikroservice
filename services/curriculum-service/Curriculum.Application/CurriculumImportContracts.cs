namespace Curriculum.Application;

// ADR-003 A4 (09.12.2026): bulk import of the lesson–unit–topic tree and the change history, in the panel's Müfredat section.
// Outcomes come with their official programmes (content packs, the outcome editor); this import does not touch them.

/// <summary>A tree to import (format <c>curriculum-tree/v1</c>). Records are matched by (source, sourceId); nothing is deleted.</summary>
public sealed record CurriculumImportPackage(string? Format, string? Source, IReadOnlyList<CurriculumImportLesson>? Lessons);

public sealed record CurriculumImportLesson(string? SourceId, string? Name, string? ExamCode, int? Grade, IReadOnlyList<CurriculumImportUnit>? Units);

public sealed record CurriculumImportUnit(string? SourceId, string? Name, int? Order, IReadOnlyList<CurriculumImportTopic>? Topics);

/// <param name="Children">Sub-topics (one level is usual; deeper levels are allowed).</param>
public sealed record CurriculumImportTopic(string? SourceId, string? Name, int? Order, int? EstimatedMinutes, int? YieldWeight,
    IReadOnlyList<CurriculumImportTopic>? Children);

/// <summary>Apply: the fingerprint of the preview that was reviewed, and the reason kept in the change history.</summary>
public sealed record CurriculumImportRequest(CurriculumImportPackage? Package, string? Fingerprint, string? Reason);

public sealed record CurriculumImportCount(int New, int Changed, int Unchanged);

public sealed record CurriculumImportIssue(string Path, string Message);

/// <param name="Action">New (added inactive) or Changed.</param>
public sealed record CurriculumImportChange(string Kind, string Path, string Action, string? Before, string? After);

/// <param name="Fingerprint">Changes when the package or the stored tree changes; apply refuses an older one.</param>
/// <param name="Changes">The first 200 changes, in tree order.</param>
public sealed record CurriculumImportPreview(string Fingerprint, string Source, CurriculumImportCount Lessons, CurriculumImportCount Units,
    CurriculumImportCount Topics, IReadOnlyList<CurriculumImportIssue> Issues, IReadOnlyList<CurriculumImportChange> Changes, int TotalChanges,
    bool CanApply);

public sealed record CurriculumImportResult(CurriculumImportPreview Applied, long? ChangeSet);

public interface ICurriculumImports
{
    Task<CurriculumImportPreview> PreviewAsync(CurriculumImportPackage? package, CancellationToken cancellationToken);
    /// <summary>New records are added inactive (activated after review); changed names, orders and study values are updated.</summary>
    Task<CurriculumImportResult> ApplyAsync(CurriculumImportRequest request, Guid user, CancellationToken cancellationToken);
}

/// <param name="Kind">changes (an edit), baseline (a pack's full import) or other.</param>
/// <param name="Upserts">Rows added or changed, per list (lessons, units, topics, outcomes, ...).</param>
/// <param name="Deletes">Link rows removed, per list.</param>
public sealed record CurriculumChangeSetSummary(long Sequence, DateTime PublishedAt, Guid? PublishedBy, string Summary, string Kind,
    IReadOnlyDictionary<string, int> Upserts, IReadOnlyDictionary<string, int> Deletes);

public sealed record CurriculumChangeSetPage(IReadOnlyList<CurriculumChangeSetSummary> Items, int Total, int Page, int PageSize);

/// <param name="Action">Upsert or Delete.</param>
/// <param name="Name">The row's name or code when it has one.</param>
public sealed record CurriculumChangeSetRow(string List, string Action, string Key, string? Name, bool? IsActive);

/// <param name="Truncated">More than 500 rows; the first 500 are listed.</param>
public sealed record CurriculumChangeSetDetail(CurriculumChangeSetSummary Summary, IReadOnlyList<CurriculumChangeSetRow> Rows, bool Truncated);

public interface ICurriculumHistory
{
    Task<CurriculumChangeSetPage> ListAsync(string? search, string? list, int page, int pageSize, CancellationToken cancellationToken);
    Task<CurriculumChangeSetDetail> GetAsync(long sequence, CancellationToken cancellationToken);
}

/// <summary>An example package for the panel's "örnek dosya" link.</summary>
public static class CurriculumImportTemplate
{
    public static CurriculumImportPackage Example { get; } = new("curriculum-tree/v1", "meb-2026", [
        new("lgs-mat-8", "Matematik", "LGS", 8, [
            new("lgs-mat-8-u1", "Çarpanlar ve Katlar", 1, [
                new("lgs-mat-8-u1-t1", "Çarpanlar", 1, null, null, [
                    new("lgs-mat-8-u1-t1-a", "Asal çarpanlar", 1, 40, 3, null),
                    new("lgs-mat-8-u1-t1-b", "EBOB ve EKOK", 2, 60, 4, null)
                ])
            ])
        ])
    ]);
}
