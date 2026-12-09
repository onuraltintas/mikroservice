namespace Content.Application;

// ADR-002 F1 (09.12.2026): questions from a spreadsheet. The place in the curriculum is chosen once for the file
// (lesson, unit, topic); each row may name its outcome by code. Rows become drafts; nothing is sent to review.

/// <param name="ExamCodes">Comma-separated exam codes for the whole file (e.g. "lgs").</param>
public sealed record QuestionImportPlacement(Guid LibraryId, Guid LessonId, Guid? UnitId, Guid? TopicId, int? Grade, string? ExamCodes);

/// <param name="Row">The spreadsheet row number (2 is the first question).</param>
/// <param name="Type">single, multiple, trueFalse or shortText.</param>
public sealed record QuestionImportRow(int Row, string Title, string Type, int Choices, string? OutcomeCode, IReadOnlyList<string> Issues);

/// <param name="Fingerprint">The file and the place; importing needs the fingerprint of the preview that was looked at.</param>
public sealed record QuestionImportPreview(string Fingerprint, int Total, int Ready, IReadOnlyList<QuestionImportRow> Rows, bool CanImport);

public sealed record QuestionImportResult(int Created, IReadOnlyList<Guid> ItemIds);

public interface IQuestionImports
{
    byte[] Template();
    Task<QuestionImportPreview> PreviewAsync(QuestionImportPlacement placement, Stream workbook, CancellationToken cancellationToken);
    /// <summary>All rows or none: a file with a problem creates nothing.</summary>
    Task<QuestionImportResult> ImportAsync(QuestionImportPlacement placement, Stream workbook, string fingerprint, Guid by, CancellationToken cancellationToken);
}

public sealed record QtiSkipped(string Title, string Problem);
public sealed record QtiImportResult(int Created, IReadOnlyList<Guid> ItemIds, IReadOnlyList<QtiSkipped> Skipped);

/// <summary>ADR-002 F5: QTI 3.0 export of one question version and import of QTI items as drafts.</summary>
public interface IQtiTransfer
{
    Task<(byte[] Zip, string FileName)?> ExportAsync(Guid id, int? versionNo, CancellationToken cancellationToken);
    Task<QtiImportResult> ImportAsync(QuestionImportPlacement placement, Stream file, Guid by, CancellationToken cancellationToken);
}
