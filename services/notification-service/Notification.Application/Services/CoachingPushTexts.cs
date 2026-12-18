namespace Notification.Application.Services;

/// <summary>
/// User decision 17.12.2026: what a phone shows for a coaching notice. Others may see a locked screen, so it says only what
/// happened: no message text, grade or amount.
/// User decision 18.12.2026: a message notice names its sender ("Ahmet Keke sana mesaj gönderdi."), never what was written.
/// </summary>
public static class CoachingPushTexts
{
    /// <summary>The mobile app's key in the push settings (one Firebase project per app).</summary>
    public const string App = "maxkoc";
    public const string Title = "maxkoç";
    private static readonly TimeSpan QuietFrom = TimeSpan.FromHours(22), QuietUntil = TimeSpan.FromHours(8);
    private static readonly TimeZoneInfo Turkey = TimeZoneInfo.FindSystemTimeZoneById("Europe/Istanbul");

    private static readonly Dictionary<string, string> Texts = new(StringComparer.Ordinal)
    {
        ["SessionScheduled"] = "Yeni bir koçluk seansı planlandı.",
        ["SessionUpdated"] = "Bir koçluk seansı değişti.",
        ["SessionCancelled"] = "Bir koçluk seansı iptal edildi.",
        ["SessionReminder"] = "Yaklaşan bir koçluk seansı var.",
        ["AssignmentCreated"] = "Yeni bir ödev var.",
        ["AssignmentUpdated"] = "Bir ödev değişti.",
        ["AssignmentCancelled"] = "Bir ödev iptal edildi.",
        ["AssignmentSubmitted"] = "Bir ödev teslim edildi.",
        ["AssignmentGraded"] = "Bir ödev değerlendirildi.",
        ["AssignmentDueReminder"] = "Teslim tarihi yaklaşan bir ödev var.",
        ["CoachingMessage"] = "Yeni bir mesaj var.",
        ["CoachingInstitutionMessage"] = "Bir veliden yeni mesaj var.",
        ["FeeOverdueReminder"] = "Bir ödeme hatırlatması var.",
        ["InvitationAccepted"] = "Bir davet kabul edildi.",
        ["TeacherLinkEnded"] = "Öğretmen bağlantısında bir değişiklik var.",
        ["ExamResultAdded"] = "Yeni bir sınav sonucu var.",
        ["ExamResultUpdated"] = "Bir sınav sonucu değişti.",
        ["ExamUpdated"] = "Bir sınav değişti.",
        ["GoalCreated"] = "Yeni bir hedef var.",
        ["GoalUpdated"] = "Bir hedef değişti.",
        ["StudyPlanReminder"] = "Çalışma planında bugün için görevler var.",
        ["StudyPlanOverdueReminder"] = "Çalışma planında bekleyen görevler var.",
        ["StudyPlanEndingReminder"] = "Çalışma planının bitmesine az kaldı.",
        ["ParentWeeklySummary"] = "Haftalık özet hazır.",
        ["ParentAssignmentCreated"] = "Çocuğunun yeni bir ödevi var.",
        ["ParentAssignmentGraded"] = "Çocuğunun bir ödevi değerlendirildi.",
        ["ParentAssignmentOverdue"] = "Çocuğunun geciken bir ödevi var.",
        ["ParentAnnouncement"] = "Kurumdan yeni bir duyuru var.",
        ["SubscriptionExpiring"] = "Aboneliğin bitmesine az kaldı.",
        ["SubscriptionExpired"] = "Abonelik sona erdi.",
    };

    private static readonly HashSet<string> NamesSender = new(StringComparer.Ordinal) { "CoachingMessage", "CoachingInstitutionMessage" };

    /// <summary>The phone text for a notice type; a message notice uses the in-app note, which names only the sender.</summary>
    public static string? ForType(string? type, string? notice = null)
    {
        if (type is null || !Texts.TryGetValue(type, out var text)) return null;
        return NamesSender.Contains(type) && !string.IsNullOrWhiteSpace(notice) ? notice.Trim() : text;
    }

    /// <summary>Between 22.00 and 08.00 (Türkiye time) a notice waits for the morning; otherwise null.</summary>
    public static DateTimeOffset? NotBefore(DateTimeOffset now)
    {
        var local = TimeZoneInfo.ConvertTime(now, Turkey);
        if (local.TimeOfDay >= QuietUntil && local.TimeOfDay < QuietFrom) return null;
        var morning = (local.TimeOfDay >= QuietFrom ? local.Date.AddDays(1) : local.Date) + QuietUntil;
        return new DateTimeOffset(morning, Turkey.GetUtcOffset(morning)).ToUniversalTime();
    }
}
