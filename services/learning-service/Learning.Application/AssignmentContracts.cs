using Learning.Domain;

namespace Learning.Application;

public sealed record ClassView(Guid Id, string Name, string Code, int MemberCount, DateTime CreatedAt, DateTime? ArchivedAt);

public sealed record ClassRequest(string Name);

public sealed record MemberView(Guid StudentId, string DisplayName, DateTime JoinedAt);

public sealed record StudentClassView(Guid Id, string Name, DateTime JoinedAt);

public sealed record JoinClassRequest(string Code);

public sealed record AssignmentItemView(Guid Id, int Order, Guid PackageItemId, Guid TopicId, Guid ContentId, string ContentType, string Title,
    PackageItemRole Role, string RoleName, bool IsTest);

/// <param name="StudentIds">The students to give it to; null gives it to the whole class, also to those who join later.</param>
public sealed record AssignmentRequest(Guid ClassId, string Title, string? Instructions, DateTime? AvailableFrom, DateTime DueAt, bool AllowLate,
    IReadOnlyList<Guid> PackageItemIds, IReadOnlyList<Guid>? StudentIds);

public sealed record AssignmentView(Guid Id, Guid ClassId, string ClassName, string Title, string? Instructions, DateTime? AvailableFrom, DateTime DueAt,
    bool AllowLate, bool AllMembers, AssignmentStatus Status, DateTime CreatedAt, DateTime? PublishedAt, IReadOnlyList<AssignmentItemView> Items,
    int Recipients, int Submitted, int NeedsGrading);

/// <summary>Which assignments the teacher lists; <paramref name="Search"/> looks in the title.</summary>
public sealed record AssignmentQuery(Guid? ClassId, AssignmentStatus? Status, string? Search, int? Page, int? PageSize);

public sealed record RecipientRow(Guid StudentId, string DisplayName, RecipientStatus Status, DateTime? SubmittedAt, bool Late, double? Score,
    double? Max, double? Percent, bool NeedsGrading, string? TeacherNote, int ItemsDone);

/// <summary>"Ödev takibi": every student's state on one assignment.</summary>
public sealed record AssignmentReport(AssignmentView Assignment, IReadOnlyList<RecipientRow> Students, double? AveragePercent);

public sealed record GradingAnswer(Guid SessionId, int Index, Guid ContentId, int VersionNo, AnswerOutcome Outcome, double Score, double Max,
    string? ResponseJson);

/// <summary>One student's work on an assignment, for the teacher to read and grade open-ended answers.</summary>
public sealed record StudentWork(RecipientRow Student, IReadOnlyList<GradingAnswer> Answers);

public sealed record AnswerGrade(Guid SessionId, int Index, double Score);

public sealed record GradeRequest(IReadOnlyList<AnswerGrade>? Answers, string? Note);

public sealed record TeacherTopicItem(Guid Id, Guid ContentId, string ContentType, string Title, PackageItemRole Role, string RoleName);

public sealed record TeacherTopic(Guid Id, string Name, string UnitName, IReadOnlyList<TeacherTopicItem> Items);

/// <summary>A lesson's published topics and their items, for the teacher to pick from.</summary>
public sealed record TeacherLesson(CurriculumLessonInfo Lesson, IReadOnlyList<TeacherTopic> Topics);

public sealed record MyAssignmentRow(Guid Id, string Title, string ClassName, DateTime? AvailableFrom, DateTime DueAt, bool AllowLate,
    RecipientStatus Status, DateTime? SubmittedAt, bool Late, double? Percent, bool NeedsGrading, int Items, int ItemsDone, bool IsOpen);

public sealed record MyAssignmentItem(Guid Id, Guid PackageItemId, Guid TopicId, string ContentType, string Title, PackageItemRole Role, string RoleName,
    bool IsTest, bool Done, Guid? SessionId, double? Percent);

public sealed record MyAssignment(MyAssignmentRow Assignment, string? Instructions, string? TeacherNote, IReadOnlyList<MyAssignmentItem> Items);

/// <summary>ADR-004 L2.1: classes and assignments, the teacher's side.</summary>
public interface ITeacherAssignments
{
    Task<IReadOnlyList<CurriculumLessonInfo>> LessonsAsync(CancellationToken cancellationToken);
    Task<TeacherLesson?> LessonAsync(Guid lessonId, CancellationToken cancellationToken);
    Task<IReadOnlyList<ClassView>> ClassesAsync(Guid ownerId, CancellationToken cancellationToken);
    Task<ClassView> CreateClassAsync(Guid ownerId, string product, ClassRequest request, CancellationToken cancellationToken);
    Task<ClassView?> RenameClassAsync(Guid ownerId, Guid classId, ClassRequest request, CancellationToken cancellationToken);
    Task<ClassView?> NewCodeAsync(Guid ownerId, Guid classId, CancellationToken cancellationToken);
    Task<bool> ArchiveClassAsync(Guid ownerId, Guid classId, CancellationToken cancellationToken);
    Task<IReadOnlyList<MemberView>?> MembersAsync(Guid ownerId, Guid classId, CancellationToken cancellationToken);
    Task<bool> RemoveMemberAsync(Guid ownerId, Guid classId, Guid studentId, CancellationToken cancellationToken);
    /// <summary>The teacher's assignments, a page at a time, the latest due date first.</summary>
    Task<Paged<AssignmentView>> AssignmentsAsync(Guid ownerId, AssignmentQuery query, CancellationToken cancellationToken);
    Task<AssignmentView?> CreateAsync(Guid ownerId, AssignmentRequest request, CancellationToken cancellationToken);
    Task<AssignmentView?> EditAsync(Guid ownerId, Guid assignmentId, AssignmentRequest request, CancellationToken cancellationToken);
    Task<AssignmentView?> PublishAsync(Guid ownerId, Guid assignmentId, CancellationToken cancellationToken);
    Task<AssignmentView?> CloseAsync(Guid ownerId, Guid assignmentId, CancellationToken cancellationToken);
    Task<AssignmentReport?> ReportAsync(Guid ownerId, Guid assignmentId, CancellationToken cancellationToken);
    Task<StudentWork?> WorkAsync(Guid ownerId, Guid assignmentId, Guid studentId, CancellationToken cancellationToken);
    Task<RecipientRow?> GradeAsync(Guid ownerId, Guid assignmentId, Guid studentId, GradeRequest request, CancellationToken cancellationToken);
}

/// <summary>ADR-004 L2.1–L2.2: classes and assignments, the student's side.</summary>
public interface IStudentAssignments
{
    Task<StudentClassView> JoinAsync(Guid studentId, string displayName, JoinClassRequest request, CancellationToken cancellationToken);
    Task<IReadOnlyList<StudentClassView>> MyClassesAsync(Guid studentId, CancellationToken cancellationToken);
    Task<IReadOnlyList<MyAssignmentRow>> AssignmentsAsync(Guid studentId, CancellationToken cancellationToken);
    Task<MyAssignment?> AssignmentAsync(Guid studentId, Guid assignmentId, CancellationToken cancellationToken);
    Task<TestSessionView?> StartTestAsync(Guid studentId, Guid assignmentId, Guid assignmentItemId, CancellationToken cancellationToken);
    Task<MyAssignmentRow?> SubmitAsync(Guid studentId, Guid assignmentId, CancellationToken cancellationToken);
}
