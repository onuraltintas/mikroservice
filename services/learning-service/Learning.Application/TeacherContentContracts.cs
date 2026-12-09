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
    /// <summary>
    /// The answers to the teacher's questions, newest first (at most <see cref="MaxAnswers"/>); <paramref name="pending"/>: only
    /// open-ended ones waiting for a grade; <paramref name="classId"/>: only the students of that class of the teacher.
    /// </summary>
    Task<IReadOnlyList<TeacherAnswerRow>> AnswersAsync(Guid teacherId, bool pending, Guid? classId, CancellationToken cancellationToken);
    public const int MaxAnswers = 500;
    Task<TeacherAnswerRow?> GradeAsync(Guid teacherId, Guid answerId, GradeAnswerRequest request, CancellationToken cancellationToken);
    Task<ReportView> ReportAsync(Guid studentId, ReportRequest request, CancellationToken cancellationToken);
    Task<IReadOnlyList<ReportView>> ReportsAsync(bool open, CancellationToken cancellationToken);
    Task<ReportView?> CloseAsync(Guid reportId, Guid by, CloseReportRequest request, CancellationToken cancellationToken);
}
