using Learning.Application;
using Learning.Domain;
using EduPlatform.Shared.Kernel.Exceptions;
using Microsoft.EntityFrameworkCore;

namespace Learning.Infrastructure;

public sealed class TopicPackageService(LearningDbContext db, IContentCatalog content, ICurriculumTree curriculum, TimeProvider clock)
    : ITopicPackages
{
    private DateTime Now => clock.GetUtcNow().UtcDateTime;

    public async Task<IReadOnlyList<CurriculumLessonInfo>> ListLessonsAsync(CancellationToken cancellationToken) =>
        (await curriculum.ListLessonsAsync(cancellationToken)).Where(lesson => lesson.IsActive)
            .OrderBy(lesson => lesson.ExamCode ?? "").ThenBy(lesson => lesson.Grade ?? 0).ThenBy(lesson => lesson.Name, StringComparer.Create(new("tr-TR"), true))
            .ToArray();

    public async Task<EditorLessonPage?> GetLessonAsync(Guid lessonId, CancellationToken cancellationToken)
    {
        if (await curriculum.GetLessonAsync(lessonId, cancellationToken) is not { } tree) return null;
        var units = tree.Units.ToDictionary(unit => unit.Id);
        // A topic with sub-topics is a heading; content and packages hang on the topics students study.
        var parents = tree.Topics.Where(topic => topic.ParentId is not null).Select(topic => topic.ParentId!.Value).ToHashSet();
        var topics = tree.Topics.Where(topic => !parents.Contains(topic.Id)).ToArray();
        var ids = topics.Select(topic => topic.Id).ToArray();
        var packages = await db.Packages.AsNoTracking().Where(package => ids.Contains(package.TopicId))
            .Select(package => new { package.TopicId, package.Status, Count = package.Items.Count }).ToDictionaryAsync(row => row.TopicId, cancellationToken);
        var counts = new Dictionary<Guid, IReadOnlyDictionary<string, int>>();
        if (ids.Length > 0)
            foreach (var row in await content.SummarizeTopicsAsync(ids, cancellationToken)) counts[row.TopicId] = row.Counts;
        var rows = topics
            .OrderBy(topic => units.TryGetValue(topic.UnitId, out var unit) ? unit.Order : int.MaxValue).ThenBy(topic => topic.Order)
            .Select(topic =>
            {
                packages.TryGetValue(topic.Id, out var package);
                return new EditorTopicRow(topic.Id, topic.UnitId, units.TryGetValue(topic.UnitId, out var unit) ? unit.Name : "",
                    topic.Name, topic.Order, topic.IsActive, package?.Status, package?.Count ?? 0,
                    counts.TryGetValue(topic.Id, out var count) ? count : new Dictionary<string, int>());
            }).ToArray();
        return new EditorLessonPage(tree.Lesson, rows, rows.Count(row => row.ContentCounts.Count == 0),
            rows.Count(row => row.PackageStatus != PackageStatus.Published));
    }

    public async Task<TopicPackagePage> GetTopicAsync(Guid topicId, CancellationToken cancellationToken)
    {
        var available = await content.ListTopicAsync(topicId, cancellationToken);
        var package = await Load(topicId, tracking: false, cancellationToken);
        return new TopicPackagePage(topicId, package is null ? null : View(package, available), available);
    }

    public async Task<PackageView> SaveAsync(Guid topicId, SavePackageRequest request, Guid by, CancellationToken cancellationToken)
    {
        if (request.Items is null) throw new BusinessRuleException("Learning.PackageItems", "İçerik listesi gönderilmelidir.");
        var available = (await content.ListTopicAsync(topicId, cancellationToken)).ToDictionary(item => item.ContentId);
        var inputs = request.Items.Select(item => available.TryGetValue(item.ContentId, out var found)
                ? new PackageItemInput(found.ContentId, found.VersionNo, found.Type, found.Title, item.Role, item.RequiredForCompletion, item.EstimatedMinutes)
                : throw new BusinessRuleException("Learning.PackageContent", "Seçilen içeriklerden biri bu konuda yayımlanmış değil. Listeyi yenileyin."))
            .ToArray();

        var package = await Load(topicId, tracking: true, cancellationToken);
        if (package is null)
        {
            if (request.Revision is not null)
                throw new BusinessRuleException("Learning.PackageChanged", "Paket siz düzenlerken silindi. Sayfayı yenileyin.");
            await EnsureTopicAsync(request.LessonId, topicId, cancellationToken);
            package = TopicPackage.Create(topicId, request.LessonId, by, Now);
            db.Packages.Add(package);
        }
        else
        {
            package.CheckRevision(request.Revision ?? 0);
        }

        var old = package.Items.ToArray();
        package.ReplaceItems(inputs, by, Now);
        db.PackageItems.RemoveRange(old);
        db.PackageItems.AddRange(package.Items);
        await SaveAsync(cancellationToken);
        return View(package, available.Values.ToArray());
    }

    public Task<PackageView?> PublishAsync(Guid topicId, int revision, Guid by, CancellationToken cancellationToken) =>
        ChangeAsync(topicId, revision, package => package.Publish(by, Now), cancellationToken);

    public Task<PackageView?> UnpublishAsync(Guid topicId, int revision, Guid by, CancellationToken cancellationToken) =>
        ChangeAsync(topicId, revision, package => package.Unpublish(by, Now), cancellationToken);

    private async Task<PackageView?> ChangeAsync(Guid topicId, int revision, Action<TopicPackage> change, CancellationToken cancellationToken)
    {
        if (await Load(topicId, tracking: true, cancellationToken) is not { } package) return null;
        package.CheckRevision(revision);
        change(package);
        await SaveAsync(cancellationToken);
        return View(package, await content.ListTopicAsync(topicId, cancellationToken));
    }

    private async Task EnsureTopicAsync(Guid lessonId, Guid topicId, CancellationToken cancellationToken)
    {
        var tree = await curriculum.GetLessonAsync(lessonId, cancellationToken);
        if (tree is null || tree.Topics.All(topic => topic.Id != topicId))
            throw new BusinessRuleException("Learning.PackagePlace", "Konu bu derste bulunamadı.");
    }

    private async Task SaveAsync(CancellationToken cancellationToken)
    {
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException)
        {
            // Another editor changed the package (revision) or made the topic's package first (unique topic).
            throw new BusinessRuleException("Learning.PackageChanged", "Paket siz düzenlerken değişti. Sayfayı yenileyip tekrar deneyin.");
        }
    }

    private Task<TopicPackage?> Load(Guid topicId, bool tracking, CancellationToken cancellationToken)
    {
        var query = db.Packages.Include(package => package.Items).Where(package => package.TopicId == topicId);
        return (tracking ? query : query.AsNoTracking()).FirstOrDefaultAsync(cancellationToken);
    }

    internal static PackageView View(TopicPackage package, IReadOnlyCollection<ContentTopicItem> available)
    {
        var latest = available.ToDictionary(item => item.ContentId, item => item.VersionNo);
        return new PackageView(package.Id, package.TopicId, package.LessonId, package.Status, package.Revision, package.UpdatedAt,
            package.PublishedAt, package.Items.OrderBy(item => item.SortOrder).Select(item => new PackageItemView(item.Id, item.ContentId,
                item.VersionNo, item.ContentType, item.Title, item.Role, PackageRules.RoleName(item.Role), item.SortOrder,
                item.RequiredForCompletion, item.EstimatedMinutes, latest.TryGetValue(item.ContentId, out var version) ? version : null)).ToArray());
    }
}
