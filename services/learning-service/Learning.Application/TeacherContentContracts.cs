namespace Learning.Application;

/// <summary>ADR-004 L4.3: an item a teacher of the student wrote for the topic ("Öğretmeninden").</summary>
public sealed record TeacherWrittenItem(Guid ContentId, int VersionNo, string Type, string Title, string ClassName);

public sealed record TeacherItemDelivery(Guid TopicId, ContentDelivery Content, IReadOnlyList<ContentMediaLink> Media);

/// <summary>A student's answer to a teacher's question: <c>{"parts": {"a": …}}</c>, as in tests.</summary>
public sealed record TeacherAnswerRequest(System.Text.Json.JsonElement Response);

/// <summary>Scored on the content service (the key never leaves it). <paramref name="NeedsManual"/>: an open-ended answer the teacher reads.</summary>
public sealed record TeacherAnswerCheck(double Score, double Max, bool NeedsManual, bool Correct);

public sealed record ReportRequest(Guid ContentId, int VersionNo, string? Reason, string? Note);

public sealed record ReportView(Guid Id, Guid ContentId, int VersionNo, string Reason, string? Note, string Status, DateTime CreatedAt,
    DateTime? ClosedAt, string? Resolution);

public sealed record CloseReportRequest(string? Resolution);

public interface ITeacherContent
{
    Task<IReadOnlyList<TeacherWrittenItem>> TopicItemsAsync(Guid studentId, Guid topicId, CancellationToken cancellationToken);
    Task<TeacherItemDelivery?> OpenAsync(Guid studentId, Guid topicId, Guid contentId, CancellationToken cancellationToken);
    /// <summary>Checks an answer to a teacher's question; nothing is recorded. Null when the item is not the student's to open.</summary>
    Task<TeacherAnswerCheck?> CheckAsync(Guid studentId, Guid topicId, Guid contentId, TeacherAnswerRequest request, CancellationToken cancellationToken);
    Task<ReportView> ReportAsync(Guid studentId, ReportRequest request, CancellationToken cancellationToken);
    Task<IReadOnlyList<ReportView>> ReportsAsync(bool open, CancellationToken cancellationToken);
    Task<ReportView?> CloseAsync(Guid reportId, Guid by, CloseReportRequest request, CancellationToken cancellationToken);
}
