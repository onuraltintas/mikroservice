using EduPlatform.Shared.Kernel.Exceptions;

namespace Learning.Domain;

/// <summary>What a content item is for on a topic page (ADR-004 5). The content service knows only the item's type.</summary>
public enum PackageItemRole
{
    /// <summary>Konu anlatımı: video, lesson page, document or audio.</summary>
    Lecture,
    /// <summary>Özet.</summary>
    Summary,
    /// <summary>Sesli özet (podcast).</summary>
    AudioSummary,
    /// <summary>Etkileşimli etkinlik.</summary>
    Activity,
    /// <summary>Oyun.</summary>
    Game,
    /// <summary>Alıştırma: single questions to practise with.</summary>
    Practice,
    /// <summary>Konu testi: finishing it completes the topic.</summary>
    TopicTest,
    /// <summary>Çıkmış sorular.</summary>
    PastQuestions,
    /// <summary>Belge (PDF, çalışma kâğıdı).</summary>
    Document
}

public enum PackageStatus
{
    Draft,
    Published
}

/// <summary>An item the editor puts on a topic package; the content service tells its type and title.</summary>
public sealed record PackageItemInput(Guid ContentId, int VersionNo, string ContentType, string Title, PackageItemRole Role,
    bool RequiredForCompletion, int? EstimatedMinutes);

public static class PackageRules
{
    public const int MaxItems = 60;

    /// <summary>The content types (as the content service names them) each role takes.</summary>
    public static readonly IReadOnlyDictionary<PackageItemRole, string[]> Types = new Dictionary<PackageItemRole, string[]>
    {
        [PackageItemRole.Lecture] = ["Video", "Lesson", "Document", "Audio"],
        [PackageItemRole.Summary] = ["Lesson", "Document", "Video"],
        [PackageItemRole.AudioSummary] = ["Audio"],
        [PackageItemRole.Activity] = ["Html5Activity", "H5P"],
        [PackageItemRole.Game] = ["Game", "Html5Activity", "H5P"],
        [PackageItemRole.Practice] = ["Question", "AssessmentForm"],
        [PackageItemRole.TopicTest] = ["AssessmentForm", "Question"],
        [PackageItemRole.PastQuestions] = ["Question", "AssessmentForm"],
        [PackageItemRole.Document] = ["Document"]
    };

    public static bool Fits(PackageItemRole role, string contentType) =>
        Types.TryGetValue(role, out var types) && types.Contains(contentType, StringComparer.Ordinal);

    public static string RoleName(PackageItemRole role) => role switch
    {
        PackageItemRole.Lecture => "Konu anlatımı",
        PackageItemRole.Summary => "Özet",
        PackageItemRole.AudioSummary => "Sesli özet",
        PackageItemRole.Activity => "Etkinlik",
        PackageItemRole.Game => "Oyun",
        PackageItemRole.Practice => "Alıştırma",
        PackageItemRole.TopicTest => "Konu testi",
        PackageItemRole.PastQuestions => "Çıkmış sorular",
        PackageItemRole.Document => "Belge",
        _ => role.ToString()
    };
}

/// <summary>
/// The content of one curriculum topic as maxöğren shows it (ADR-004 5). Items point at a published version of a content
/// item; a newer version reaches students only when the editor takes it. A topic without a published package is not shown.
/// </summary>
public sealed class TopicPackage
{
    private readonly List<TopicPackageItem> _items = [];

    private TopicPackage() { }

    public Guid Id { get; private set; } = Guid.NewGuid();
    /// <summary>The curriculum-service topic; one package per topic.</summary>
    public Guid TopicId { get; private set; }
    public Guid LessonId { get; private set; }
    public PackageStatus Status { get; private set; }
    /// <summary>Grows with every change; a save names the revision it changes.</summary>
    public int Revision { get; private set; } = 1;
    public Guid CreatedBy { get; private set; }
    public DateTime CreatedAt { get; private set; }
    public Guid? UpdatedBy { get; private set; }
    public DateTime? UpdatedAt { get; private set; }
    public DateTime? PublishedAt { get; private set; }
    public IReadOnlyList<TopicPackageItem> Items => _items;

    public static TopicPackage Create(Guid topicId, Guid lessonId, Guid by, DateTime now)
    {
        if (topicId == Guid.Empty || lessonId == Guid.Empty)
            throw new BusinessRuleException("Learning.PackagePlace", "Konu paketi bir derse ve konuya bağlı olmalıdır.");
        return new TopicPackage { TopicId = topicId, LessonId = lessonId, CreatedBy = by, CreatedAt = now, Status = PackageStatus.Draft };
    }

    public void ReplaceItems(IReadOnlyList<PackageItemInput> items, Guid by, DateTime now)
    {
        if (items.Count > PackageRules.MaxItems)
            throw new BusinessRuleException("Learning.PackageTooLarge", $"Bir konu paketinde en çok {PackageRules.MaxItems} içerik olabilir.");
        if (items.Select(item => item.ContentId).Distinct().Count() != items.Count)
            throw new BusinessRuleException("Learning.PackageDuplicate", "Bir içerik pakete bir kez eklenebilir.");
        foreach (var item in items)
        {
            if (item.VersionNo < 1)
                throw new BusinessRuleException("Learning.PackageVersion", "İçeriğin yayımlanmış bir sürümü seçilmelidir.");
            if (!PackageRules.Fits(item.Role, item.ContentType))
                throw new BusinessRuleException("Learning.PackageRole",
                    $"\"{item.Title}\" {PackageRules.RoleName(item.Role).ToLowerInvariant()} olarak eklenemez.");
            if (item.EstimatedMinutes is < 1 or > 600)
                throw new BusinessRuleException("Learning.PackageMinutes", "Tahmini süre 1 ile 600 dakika arasında olmalıdır.");
        }
        if (Status == PackageStatus.Published && items.Count == 0)
            throw new BusinessRuleException("Learning.PackageEmpty", "Yayımdaki paket boşaltılamaz; önce yayından kaldırın.");

        _items.Clear();
        for (var i = 0; i < items.Count; i++)
            _items.Add(TopicPackageItem.Create(Id, items[i], i + 1));
        Touch(by, now);
    }

    public void Publish(Guid by, DateTime now)
    {
        if (_items.Count == 0)
            throw new BusinessRuleException("Learning.PackageEmpty", "Boş konu paketi yayımlanamaz.");
        Status = PackageStatus.Published;
        PublishedAt = now;
        Touch(by, now);
    }

    public void Unpublish(Guid by, DateTime now)
    {
        Status = PackageStatus.Draft;
        Touch(by, now);
    }

    public void CheckRevision(int revision)
    {
        if (revision != Revision)
            throw new BusinessRuleException("Learning.PackageChanged", "Paket siz düzenlerken değişti. Sayfayı yenileyip tekrar deneyin.");
    }

    private void Touch(Guid by, DateTime now)
    {
        UpdatedBy = by;
        UpdatedAt = now;
        Revision++;
    }
}

public sealed class TopicPackageItem
{
    private TopicPackageItem() { }

    public Guid Id { get; private set; } = Guid.NewGuid();
    public Guid PackageId { get; private set; }
    public Guid ContentId { get; private set; }
    public int VersionNo { get; private set; }
    /// <summary>The content service's type name (Video, Question, …).</summary>
    public string ContentType { get; private set; } = string.Empty;
    public string Title { get; private set; } = string.Empty;
    public PackageItemRole Role { get; private set; }
    public int SortOrder { get; private set; }
    /// <summary>Without a topic test, the topic is complete when every required item is.</summary>
    public bool RequiredForCompletion { get; private set; }
    public int? EstimatedMinutes { get; private set; }

    internal static TopicPackageItem Create(Guid packageId, PackageItemInput input, int sortOrder) => new()
    {
        PackageId = packageId, ContentId = input.ContentId, VersionNo = input.VersionNo, ContentType = input.ContentType,
        Title = input.Title.Length > 300 ? input.Title[..300] : input.Title, Role = input.Role, SortOrder = sortOrder,
        RequiredForCompletion = input.RequiredForCompletion, EstimatedMinutes = input.EstimatedMinutes
    };
}
