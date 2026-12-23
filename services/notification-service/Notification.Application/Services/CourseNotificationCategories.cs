using Notification.Application.Interfaces;

namespace Notification.Application.Services;

/// <summary>
/// maxkampüs notification choices (veli planı Aşama 6, user decision 18.12.2026): each category may come in the app, by
/// e-mail and to the phone, as the user chooses. Guardian categories are on in the app and off by e-mail until the
/// guardian turns e-mail on, because the institution may already e-mail the same news. Keys start with "Course" so they
/// never meet maxkoç's categories in the shared preference table.
/// </summary>
public static class CourseNotificationCategories
{
    public const string Guardian = "Guardian", Staff = "Staff", Student = "Student";

    /// <param name="Audience">Who sees the choice: Guardian, Staff or Student.</param>
    /// <param name="OwnEmail">The e-mail is written by Course Management itself (the new-message e-mail); it reads the choice.</param>
    public sealed record Category(string Key, string Label, bool EmailByDefault, IReadOnlyList<string> Types, string Audience, bool OwnEmail = false);

    public static IReadOnlyList<Category> All { get; } =
    [
        new("CourseMessages", "Yeni mesajlar", true, ["CourseManagement.MessageReceived"], Guardian + "," + Staff, OwnEmail: true),
        new("CourseLessons", "Ders değişikliği ve iptal", false,
            ["CourseManagement.GuardianLessonChanged", "CourseManagement.LessonScheduled", "CourseManagement.LessonRescheduled",
                "CourseManagement.LessonCancelled", "CourseManagement.LessonReminder"], Guardian + "," + Student),
        new("CourseAssignmentNew", "Yeni ödevler", false,
            ["CourseManagement.GuardianAssignmentNew", "CourseManagement.AssignmentPublished", "CourseManagement.AssignmentReminder"],
            Guardian + "," + Student),
        new("CourseAssignmentReview", "Ödev değerlendirmeleri", false,
            ["CourseManagement.GuardianAssignmentReviewed", "CourseManagement.AssignmentReviewed"], Guardian + "," + Student),
        new("CourseAbsence", "Devamsızlık", false, ["CourseManagement.GuardianAbsence"], Guardian),
        new("CourseAnnouncements", "Kurum duyuruları", false, ["CourseManagement.GuardianAnnouncement"], Guardian),
        new("CourseSubmissions", "Teslim edilen ödevler", false, ["CourseManagement.AssignmentSubmitted"], Staff),
        new("CourseAttendance", "Alınmamış yoklamalar", false, ["CourseManagement.AttendanceReminder"], Staff),
        new("CoursePayments", "Ödemeler ve vadeler", false,
            ["CourseManagement.PaymentRecorded", "CourseManagement.InstallmentUpcomingReminder", "CourseManagement.InstallmentDueReminder"], Student),
    ];

    private static readonly Dictionary<string, Category> ByType =
        All.SelectMany(category => category.Types.Select(type => (type, category))).ToDictionary(x => x.type, x => x.category, StringComparer.Ordinal);
    private static readonly Dictionary<string, Category> ByKey = All.ToDictionary(x => x.Key, StringComparer.Ordinal);

    public static Category? ForType(string? type) => type is not null && ByType.TryGetValue(type, out var category) ? category : null;
    public static Category? ForKey(string? key) => key is not null && ByKey.TryGetValue(key, out var category) ? category : null;

    /// <summary>Guardian notices open the guardian panel; everything else the institution panel.</summary>
    public static bool IsGuardianType(string? type) => type?.StartsWith("CourseManagement.Guardian", StringComparison.Ordinal) == true;
}

/// <summary>What a phone shows for a maxkampüs notice: only what happened, never a name, text, grade or amount.</summary>
public static class CoursePushTexts
{
    /// <summary>The mobile app's key in the push settings (one Firebase project per app).</summary>
    public const string App = "maxkampus";
    public const string Title = "maxkampüs";

    private static readonly Dictionary<string, string> Texts = new(StringComparer.Ordinal)
    {
        ["CourseManagement.MessageReceived"] = "Yeni bir mesajınız var.",
        ["CourseManagement.GuardianLessonChanged"] = "Çocuğunuzun ders programında bir değişiklik var.",
        ["CourseManagement.GuardianAssignmentNew"] = "Çocuğunuzun yeni bir ödevi var.",
        ["CourseManagement.GuardianAssignmentReviewed"] = "Çocuğunuzun bir ödevi değerlendirildi.",
        ["CourseManagement.GuardianAbsence"] = "Çocuğunuzla ilgili bir devamsızlık bildirimi var.",
        ["CourseManagement.GuardianAnnouncement"] = "Kurumdan yeni bir duyuru var.",
        ["CourseManagement.AssignmentSubmitted"] = "Bir ödev teslim edildi.",
        ["CourseManagement.AttendanceReminder"] = "Yoklaması alınmamış dersiniz var.",
    };

    public static string? ForType(string? type) => type is not null && Texts.TryGetValue(type, out var text) ? text : null;
}

/// <summary>maxkampüs' channel policy: the dispatcher of Course Management takes this one, not maxkoç's.</summary>
public interface ICourseNotificationChannelPolicy : INotificationChannelPolicy
{
    /// <summary>Whether the user still wants the e-mail Course Management writes itself for this category.</summary>
    Task<bool> EmailWantedAsync(Guid userId, string category, CancellationToken ct);
}
