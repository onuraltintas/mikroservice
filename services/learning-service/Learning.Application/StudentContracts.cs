using Learning.Domain;

namespace Learning.Application;

public sealed record StudentLesson(Guid Id, string Name, string? ExamCode, int? Grade, int TopicCount);

/// <summary>The student's home: the lessons they may study that have at least one published topic.</summary>
public sealed record StudentCatalog(bool HasAccess, IReadOnlyList<string> Exams, IReadOnlyList<int> Grades, IReadOnlyList<StudentLesson> Lessons);

public sealed record StudentTopic(Guid Id, string Name, int Order, int ItemCount, int? EstimatedMinutes);

public sealed record StudentUnit(Guid Id, string Name, int Order, IReadOnlyList<StudentTopic> Topics);

public sealed record StudentLessonPage(StudentLesson Lesson, IReadOnlyList<StudentUnit> Units);

public sealed record StudentTopicItem(Guid Id, Guid ContentId, string ContentType, string Title, PackageItemRole Role, string RoleName,
    int SortOrder, bool RequiredForCompletion, int? EstimatedMinutes);

public sealed record StudentTopicSection(PackageItemRole Role, string Name, IReadOnlyList<StudentTopicItem> Items);

public sealed record StudentTopicPage(Guid TopicId, string Name, Guid LessonId, string LessonName, string UnitName,
    IReadOnlyList<StudentTopicSection> Sections);

/// <summary>One item to open: the answerless body and signed addresses for its files.</summary>
public sealed record StudentItemDelivery(Guid ItemId, Guid TopicId, ContentDelivery Content, IReadOnlyList<ContentMediaLink> Media);

/// <summary>What a student sees (ADR-004 L1.4). Every call checks the student's access to the lesson.</summary>
public interface IStudentCatalog
{
    Task<StudentCatalog> GetCatalogAsync(Guid studentId, CancellationToken cancellationToken);
    Task<StudentLessonPage?> GetLessonAsync(Guid studentId, Guid lessonId, CancellationToken cancellationToken);
    Task<StudentTopicPage?> GetTopicAsync(Guid studentId, Guid topicId, CancellationToken cancellationToken);
    Task<StudentItemDelivery?> OpenItemAsync(Guid studentId, Guid itemId, CancellationToken cancellationToken);
}
