using Learning.Domain;

namespace Learning.Application;

public sealed record PackageItemView(Guid Id, Guid ContentId, int VersionNo, string ContentType, string Title, PackageItemRole Role,
    string RoleName, int SortOrder, bool RequiredForCompletion, int? EstimatedMinutes, int? LatestVersionNo);

public sealed record PackageView(Guid Id, Guid TopicId, Guid LessonId, PackageStatus Status, int Revision, DateTime? UpdatedAt,
    DateTime? PublishedAt, IReadOnlyList<PackageItemView> Items);

/// <summary>The editor's page for one topic: its package (if any) and every published item the content service has for it.</summary>
public sealed record TopicPackagePage(Guid TopicId, PackageView? Package, IReadOnlyList<ContentTopicItem> Available);

public sealed record PackageItemRequest(Guid ContentId, PackageItemRole Role, bool RequiredForCompletion = false, int? EstimatedMinutes = null);

/// <param name="Revision">The package's revision the editor changed; null for a new package.</param>
public sealed record SavePackageRequest(Guid LessonId, int? Revision, IReadOnlyList<PackageItemRequest> Items);

public sealed record PackageActionRequest(int Revision);

/// <summary>A topic of a lesson in the editor's list: its package and how much content it has in the content service.</summary>
public sealed record EditorTopicRow(Guid TopicId, Guid UnitId, string UnitName, string Name, int Order, bool IsActive,
    PackageStatus? PackageStatus, int PackageItems, IReadOnlyDictionary<string, int> ContentCounts);

public sealed record EditorLessonPage(CurriculumLessonInfo Lesson, IReadOnlyList<EditorTopicRow> Topics, int TopicsWithoutContent,
    int TopicsWithoutPackage);

/// <summary>maxöğren's editors: topic packages and the list of topics whose content is missing (ADR-004 L1.2).</summary>
public interface ITopicPackages
{
    Task<IReadOnlyList<CurriculumLessonInfo>> ListLessonsAsync(CancellationToken cancellationToken);
    Task<EditorLessonPage?> GetLessonAsync(Guid lessonId, CancellationToken cancellationToken);
    Task<TopicPackagePage> GetTopicAsync(Guid topicId, CancellationToken cancellationToken);
    Task<PackageView> SaveAsync(Guid topicId, SavePackageRequest request, Guid by, CancellationToken cancellationToken);
    Task<PackageView?> PublishAsync(Guid topicId, int revision, Guid by, CancellationToken cancellationToken);
    Task<PackageView?> UnpublishAsync(Guid topicId, int revision, Guid by, CancellationToken cancellationToken);
}
