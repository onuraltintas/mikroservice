namespace EduPlatform.Shared.Contracts.Authorization;

/// <summary>
/// Permission keys used across bounded contexts. Identity owns persistence and
/// role assignment; other services consume these stable contract values.
/// </summary>
public static class PlatformPermissions
{
    public static class Institutions
    {
        public const string View = "Permissions.Institutions.View";
        public const string Manage = "Permissions.Institutions.Manage";
    }

    public static class Coaching
    {
        public const string View = "Permissions.Coaching.View";
        public const string Manage = "Permissions.Coaching.Manage";
        public const string ContentManage = "Permissions.Coaching.ContentManage";
        public const string SubscriptionManage = "Permissions.Coaching.SubscriptionManage";
    }

    public static class SpeedReading
    {
        public const string View = "Permissions.SpeedReading.View";
        public const string ContentManage = "Permissions.SpeedReading.ContentManage";
        public const string ProgramManage = "Permissions.SpeedReading.ProgramManage";
        public const string StudentProgramApprove = "Permissions.SpeedReading.StudentProgramApprove";
        public const string ProgressView = "Permissions.SpeedReading.ProgressView";
        public const string ReportView = "Permissions.SpeedReading.ReportView";
        public const string PlatformAnalyticsView = "Permissions.SpeedReading.PlatformAnalyticsView";
        public const string ReportManage = "Permissions.SpeedReading.ReportManage";
        public const string LeaderboardView = "Permissions.SpeedReading.LeaderboardView";
        public const string GamificationManage = "Permissions.SpeedReading.GamificationManage";
        public const string SettingsManage = "Permissions.SpeedReading.SettingsManage";
        public const string CommunicationsManage = "Permissions.SpeedReading.CommunicationsManage";
        /// <summary>Prices, subscriptions, payments, bank transfer review and IBAN (review H3, finding 11).</summary>
        public const string SubscriptionManage = "Permissions.SpeedReading.SubscriptionManage";
    }

    public static class Support
    {
        public const string View = "Permissions.Support.View";
        public const string Reply = "Permissions.Support.Reply";
        public const string Delete = "Permissions.Support.Delete";
    }

    public static class Notifications
    {
        public const string Templates = "Permissions.Notifications.Templates";
    }

    public static class Operations
    {
        public const string View = "Permissions.Operations.View";
    }

    public static class Privacy
    {
        public const string View = "Permissions.Privacy.View";
        public const string Manage = "Permissions.Privacy.Manage";
    }

    /// <summary>
    /// ADR-002 F1 (09.12.2026): the content studio. Authors write and send to review, reviewers approve or send back
    /// (never their own work), publishers publish and retire. The system admin has all three.
    /// </summary>
    public static class Content
    {
        public const string Author = "Permissions.Content.Author";
        public const string Review = "Permissions.Content.Review";
        public const string Publish = "Permissions.Content.Publish";
    }

    /// <summary>
    /// ADR-004 (09.12.2026): maxöğren. Manage: topic packages and the content-missing list (editors, admins).
    /// Teach: assignments, follow-up and class reports for one's own students (teachers, kurs and kurum staff).
    /// </summary>
    public static class Learning
    {
        public const string Manage = "Permissions.Learning.Manage";
        public const string Teach = "Permissions.Learning.Teach";
    }

    /// <summary>
    /// ADR-005 (09.12.2026): the "Yapay Zekâ" section. Manage covers providers, keys, models, routing, budgets,
    /// retention and the institution setting (the system admin's); Prompts is writing and measuring prompts; Usage is
    /// the usage and cost report; Conversations is the masked view of student conversations and moderation alerts.
    /// The content roles (the editors) work on prompts and conversations without holding these separately.
    /// </summary>
    public static class Ai
    {
        public const string Manage = "Permissions.Ai.Manage";
        public const string Prompts = "Permissions.Ai.Prompts";
        public const string Usage = "Permissions.Ai.Usage";
        public const string Conversations = "Permissions.Ai.Conversations";
    }

    public static IReadOnlyList<string> GetAll() =>
    [
        Institutions.View,
        Institutions.Manage,
        Coaching.View,
        Coaching.Manage,
        Coaching.ContentManage,
        Coaching.SubscriptionManage,
        SpeedReading.View,
        SpeedReading.ContentManage,
        SpeedReading.ProgramManage,
        SpeedReading.StudentProgramApprove,
        SpeedReading.ProgressView,
        SpeedReading.ReportView,
        SpeedReading.PlatformAnalyticsView,
        SpeedReading.ReportManage,
        SpeedReading.LeaderboardView,
        SpeedReading.GamificationManage,
        SpeedReading.SettingsManage,
        SpeedReading.CommunicationsManage,
        SpeedReading.SubscriptionManage,
        Support.View,
        Support.Reply,
        Support.Delete,
        Notifications.Templates,
        Operations.View,
        Privacy.View,
        Privacy.Manage,
        Content.Author,
        Content.Review,
        Content.Publish,
        Learning.Manage,
        Learning.Teach,
        Ai.Manage,
        Ai.Prompts,
        Ai.Usage,
        Ai.Conversations
    ];
}
