namespace Learning.Application;

/// <summary>ADR-004 L4.3: an item a teacher of the student wrote for the topic ("Öğretmeninden").</summary>
public sealed record TeacherWrittenItem(Guid ContentId, int VersionNo, string Type, string Title, string ClassName);

/// <param name="Answer">The student's own latest answer to this question, if they gave one.</param>
public sealed record TeacherItemDelivery(Guid TopicId, ContentDelivery Content, IReadOnlyList<ContentMediaLink> Media, MyTeacherAnswer? Answer = null);

/// <summary>The student's answer as they see it again: what they sent, how it was scored and the teacher's grade of an open-ended one.</summary>
public sealed record MyTeacherAnswer(System.Text.Json.JsonElement Response, bool NeedsManual, bool Correct, int Attempts, DateTime AnsweredAt,
    int? GradePercent, string? GradeNote, DateTime? GradedAt);

/// <summary>An answer to one of the teacher's questions. <paramref name="Text"/> is set for an open-ended answer only.</summary>
public sealed record TeacherAnswerRow(Guid Id, Guid ContentId, string Title, Guid StudentId, string StudentName, bool NeedsManual, bool Correct,
    bool FirstCorrect, int Attempts, DateTime AnsweredAt, string? Text, int? GradePercent, string? GradeNote, DateTime? GradedAt);

public sealed record GradeAnswerRequest(int Percent, string? Note);

/// <summary>
/// Which answers the teacher lists. <paramref name="Status"/>: <c>pending</c> (open-ended, waiting for a grade), <c>graded</c>,
/// <c>correct</c> or <c>wrong</c>; <paramref name="Search"/>: a part of the student's name.
/// </summary>
public sealed record TeacherAnswerQuery(string? Status, Guid? ClassId, Guid? ContentId, string? Search, int? Page, int? PageSize);

/// <summary>One of the teacher's questions and how its answers stand.</summary>
public sealed record TeacherQuestionSummary(Guid ContentId, string Title, bool Manual, int Answered, int FirstCorrect, int Correct, int Waiting, DateTime LastAnsweredAt);

/// <summary>The editors' queue of reports. <paramref name="Search"/> looks in the student's note.</summary>
public sealed record ReportQuery(bool Closed, string? Reason, string? Search, int? Page, int? PageSize);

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
    /// <summary>Checks an answer to a teacher's question and keeps it for the teacher. Null when the item is not the student's to open.</summary>
    Task<TeacherAnswerCheck?> CheckAsync(Guid studentId, Guid topicId, Guid contentId, TeacherAnswerRequest request, CancellationToken cancellationToken);
    /// <summary>The answers to the teacher's questions, a page at a time: waiting ones oldest first, the others newest first.</summary>
    Task<Paged<TeacherAnswerRow>> AnswersAsync(Guid teacherId, TeacherAnswerQuery query, CancellationToken cancellationToken);
    /// <summary>The teacher's questions that have answers (of one class, if given), the one answered last first.</summary>
    Task<IReadOnlyList<TeacherQuestionSummary>> AnswerSummaryAsync(Guid teacherId, Guid? classId, CancellationToken cancellationToken);
    Task<TeacherAnswerRow?> GradeAsync(Guid teacherId, Guid answerId, GradeAnswerRequest request, CancellationToken cancellationToken);
    Task<ReportView> ReportAsync(Guid studentId, ReportRequest request, CancellationToken cancellationToken);
    Task<Paged<ReportView>> ReportsAsync(ReportQuery query, CancellationToken cancellationToken);
    Task<ReportView?> CloseAsync(Guid reportId, Guid by, CloseReportRequest request, CancellationToken cancellationToken);
}
