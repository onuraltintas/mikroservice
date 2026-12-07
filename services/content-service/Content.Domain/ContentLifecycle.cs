using EduPlatform.Shared.Kernel.Exceptions;

namespace Content.Domain;

/// <summary>The ten content types of the plan ("İçerik türleri kataloğu"). New types are appended, never renumbered.</summary>
public enum ContentType
{
    Question,
    Stimulus,
    AssessmentForm,
    Video,
    Audio,
    Document,
    Lesson,
    H5P,
    Html5Activity,
    Game
}

public static class ContentTypes
{
    public static string DisplayName(ContentType type) => type switch
    {
        ContentType.Question => "Soru",
        ContentType.Stimulus => "Bağlam",
        ContentType.AssessmentForm => "Test / deneme",
        ContentType.Video => "Video",
        ContentType.Audio => "Ses / podcast",
        ContentType.Document => "Belge",
        ContentType.Lesson => "Ders sayfası",
        ContentType.H5P => "H5P etkinlik",
        ContentType.Html5Activity => "HTML5 etkinlik",
        ContentType.Game => "Oyun",
        _ => throw new ArgumentOutOfRangeException(nameof(type), type, null)
    };
}

/// <summary>The state of one content version. The order is the order of the lifecycle.</summary>
public enum ContentStatus
{
    Draft,
    InReview,
    Approved,
    Published,
    Retired
}

/// <summary>
/// Draft → In review → Approved → Published → Retired; changes requested in review send the version back to draft.
/// A published version never changes again: a correction starts a new draft version.
/// </summary>
public static class ContentLifecycle
{
    public static bool CanMove(ContentStatus from, ContentStatus to) => (from, to) switch
    {
        (ContentStatus.Draft, ContentStatus.InReview) => true,
        (ContentStatus.InReview, ContentStatus.Draft) => true,
        (ContentStatus.InReview, ContentStatus.Approved) => true,
        (ContentStatus.Approved, ContentStatus.Published) => true,
        (ContentStatus.Published, ContentStatus.Retired) => true,
        _ => false
    };

    public static ContentStatus Move(ContentStatus from, ContentStatus to) => CanMove(from, to)
        ? to
        : throw new BusinessRuleException("Content.StatusMoveNotAllowed",
            $"İçerik \"{Label(from)}\" durumundan \"{Label(to)}\" durumuna geçemez.");

    /// <summary>Published and retired versions are frozen; only a new draft version can carry a change.</summary>
    public static bool IsFrozen(ContentStatus status) => status is ContentStatus.Published or ContentStatus.Retired;

    public static string Label(ContentStatus status) => status switch
    {
        ContentStatus.Draft => "Taslak",
        ContentStatus.InReview => "İncelemede",
        ContentStatus.Approved => "Onaylandı",
        ContentStatus.Published => "Yayımlandı",
        ContentStatus.Retired => "Emekli",
        _ => status.ToString()
    };
}
