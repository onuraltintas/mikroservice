using System.Text.Json;
using Learning.Domain;

namespace Learning.Application;

/// <param name="SecondsSpent">Seconds since the last report (at most five minutes count).</param>
public sealed record StudyReportRequest(int? PositionSeconds, int SecondsSpent, bool Completed);

public sealed record StudyRecordView(Guid ItemId, int? PositionSeconds, int SecondsSpent, DateTime? CompletedAt);

public sealed record TopicProgressView(Guid TopicId, TopicStatus Status, DateTime? CompletedAt, double? BestScorePercent,
    double? LastScorePercent, int ItemsCompleted, int ItemsTotal, IReadOnlyList<StudyRecordView> Items);

public sealed record LessonProgressRow(Guid TopicId, TopicStatus Status, double? BestScorePercent);

public sealed record TestQuestionView(int Index, Guid ContentId, int VersionNo, double? Points, JsonElement Body,
    IReadOnlyList<ContentMediaLink> Media, JsonElement? Response, bool Flagged);

public sealed record TestSessionView(Guid Id, Guid TopicId, Guid PackageItemId, TestKind Kind, TestStatus Status, DateTime StartedAt,
    DateTime? DeadlineAt, IReadOnlyList<TestQuestionView> Questions);

/// <param name="Response">The answer as the content service scores it: {"parts": {…}}; null clears it.</param>
public sealed record AnswerRequest(JsonElement? Response, long? DurationMs, bool? Flagged);

/// <param name="Media">11.12.2026 live test: the question's images, as in the test, so the result page shows them too.</param>
public sealed record TestResultQuestion(int Index, Guid ContentId, int VersionNo, AnswerOutcome Outcome, double Score, double Max,
    JsonElement? Response, JsonElement? Solution, bool Flagged, IReadOnlyList<ContentMediaLink>? Media = null);

public sealed record TestResultView(Guid Id, Guid TopicId, TestKind Kind, DateTime StartedAt, DateTime SubmittedAt, double Score, double Max,
    double Percent, int Correct, int Wrong, int Empty, double Net, bool NeedsManual, IReadOnlyList<TestResultQuestion> Questions);

public sealed record TestHistoryRow(Guid Id, Guid TopicId, Guid LessonId, TestKind Kind, DateTime SubmittedAt, double Percent,
    int Correct, int Wrong, int Empty);

public sealed record LessonReportRow(Guid LessonId, string LessonName, int TopicsCompleted, int TopicsStarted, int Tests, double? AveragePercent,
    int StudyMinutes);

/// <summary>"Raporlarım".</summary>
/// <param name="RecentTopics">11.12.2026: the topics in progress, last studied first (at most 3), for the home page's next step.</param>
public sealed record StudentReport(int TopicsCompleted, int TopicsStarted, int StudyMinutes, int Tests, double? AveragePercent,
    int Correct, int Wrong, int Empty, IReadOnlyList<LessonReportRow> Lessons, IReadOnlyList<TestHistoryRow> RecentTests,
    IReadOnlyList<RecentTopicRow>? RecentTopics = null);

public sealed record RecentTopicRow(Guid TopicId, Guid LessonId, DateTime LastActivityAt);

/// <summary>ADR-004 L1.5: study records, tests scored on the server, topic completion and reports.</summary>
public interface IStudy
{
    Task<StudyRecordView?> ReportAsync(Guid studentId, Guid itemId, StudyReportRequest request, CancellationToken cancellationToken);
    Task<TopicProgressView?> TopicProgressAsync(Guid studentId, Guid topicId, CancellationToken cancellationToken);
    Task<IReadOnlyList<LessonProgressRow>> LessonProgressAsync(Guid studentId, Guid lessonId, CancellationToken cancellationToken);
    Task<StudentReport> GetReportAsync(Guid studentId, CancellationToken cancellationToken);
}

public interface ITests
{
    /// <summary>Starts a test on a package item, or returns the one the student has not submitted yet.</summary>
    Task<TestSessionView?> StartAsync(Guid studentId, Guid itemId, CancellationToken cancellationToken);
    Task<TestSessionView?> GetAsync(Guid studentId, Guid sessionId, CancellationToken cancellationToken);
    /// <summary>ADR-004 L5.2: "Bana göre soru çöz": up to ten questions of the topic at the student's level.</summary>
    Task<TestSessionView?> StartAdaptiveAsync(Guid studentId, Guid topicId, CancellationToken cancellationToken);
    Task<bool> AnswerAsync(Guid studentId, Guid sessionId, int index, AnswerRequest request, CancellationToken cancellationToken);
    Task<TestResultView?> SubmitAsync(Guid studentId, Guid sessionId, CancellationToken cancellationToken);
    Task<TestResultView?> ResultAsync(Guid studentId, Guid sessionId, CancellationToken cancellationToken);
    Task<IReadOnlyList<TestHistoryRow>> HistoryAsync(Guid studentId, Guid? topicId, CancellationToken cancellationToken);
}

public sealed record FavoriteView(Guid Id, FavoriteKind Kind, Guid TargetId, DateTime CreatedAt);

public sealed record FavoriteRequest(FavoriteKind Kind, Guid TargetId);

public sealed record NoteView(Guid Id, Guid ItemId, Guid TopicId, string Text, int? AtSeconds, DateTime CreatedAt, DateTime? UpdatedAt);

public sealed record NoteRequest(Guid ItemId, string Text, int? AtSeconds);

public sealed record NoteEditRequest(string Text, int? AtSeconds);

public sealed record RatingRequest(int Stars);

/// <summary>A question the student flagged in a test ("gözden geçirilecekler").</summary>
public sealed record FlaggedQuestion(Guid SessionId, int Index, Guid ContentId, int VersionNo, Guid TopicId, AnswerOutcome Outcome, DateTime? AnsweredAt);

/// <summary>ADR-004 L1.6: what a student keeps: favorites, notes, flagged questions and ratings.</summary>
public interface ITracking
{
    Task<IReadOnlyList<FavoriteView>> FavoritesAsync(Guid studentId, CancellationToken cancellationToken);
    Task<FavoriteView> AddFavoriteAsync(Guid studentId, FavoriteRequest request, CancellationToken cancellationToken);
    Task<bool> RemoveFavoriteAsync(Guid studentId, Guid favoriteId, CancellationToken cancellationToken);
    Task<IReadOnlyList<NoteView>> NotesAsync(Guid studentId, Guid? itemId, Guid? topicId, CancellationToken cancellationToken);
    Task<NoteView?> AddNoteAsync(Guid studentId, NoteRequest request, CancellationToken cancellationToken);
    Task<NoteView?> EditNoteAsync(Guid studentId, Guid noteId, NoteEditRequest request, CancellationToken cancellationToken);
    Task<bool> RemoveNoteAsync(Guid studentId, Guid noteId, CancellationToken cancellationToken);
    Task<IReadOnlyList<FlaggedQuestion>> FlaggedAsync(Guid studentId, CancellationToken cancellationToken);
    Task<bool> RateAsync(Guid studentId, Guid itemId, int stars, CancellationToken cancellationToken);
    /// <summary>11.12.2026: what the student studies for; null until they choose.</summary>
    Task<string?> GoalAsync(Guid studentId, CancellationToken cancellationToken);
    /// <summary>False when the stage is not one of <c>StudyGoal.Stages</c>.</summary>
    Task<bool> SetGoalAsync(Guid studentId, string? stage, CancellationToken cancellationToken);
}

public sealed record GoalView(string? Stage);
public sealed record GoalRequest(string? Stage);
