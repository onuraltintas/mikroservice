namespace CourseManagement.API;

/// <summary>
/// Product switches for the first release (19.11.2026): Kurs Yönetimi opens as an institution panel only.
/// Students and guardians get e-mail, not a portal; homework is recorded by the teacher without files.
/// Both switches are off unless a deployment turns them on; the code behind them stays in place.
/// </summary>
public sealed class CourseManagementFeatures
{
    public const string SectionName = "CourseManagement:Features";

    /// <summary>Student application and student invitations. Teachers still accept invitations through /participation.</summary>
    public bool StudentPortal { get; init; }

    /// <summary>Homework file uploads and downloads (needs a virus scanner in production).</summary>
    public bool AssignmentAttachments { get; init; }

    /// <summary>Written announcements to students and guardians by e-mail (18.12.2026).</summary>
    public bool Announcements { get; init; }

    /// <summary>Guardian accounts: invitations, acceptance and the guardian's own pages (veli planı Aşama 3, 18.12.2026).</summary>
    public bool GuardianPortal { get; init; }
    /// <summary>Conversations between teachers or the institution and guardians (veli planı Aşama 5); needs <see cref="GuardianPortal"/>.</summary>
    public bool Messaging { get; init; }

    /// <summary>Files in messages (veli planı Aşama 6); needs messaging and, in production, the virus scanner.</summary>
    public bool MessageAttachments { get; init; }

    /// <summary>What the panel is told: messaging works only with guardian accounts.</summary>
    public bool MessagingAvailable => Messaging && GuardianPortal;
    public bool MessageAttachmentsAvailable => MessageAttachments && MessagingAvailable;

    private const string Prefix = "/api/course-management/v1";
    private const string PublicPrefix = "/api/course-management/public";

    private static readonly string[] StudentPortalPaths =
    [
        Prefix + "/me/courses",
        Prefix + "/me/lessons",
        Prefix + "/me/attendance",
        Prefix + "/me/makeup-credits",
        Prefix + "/me/assignments",
        Prefix + "/me/finance"
    ];

    /// <summary>Whether a request path belongs to a switched-off feature and must answer 404.</summary>
    public bool IsDisabledPath(PathString path)
    {
        var value = path.Value ?? string.Empty;
        if (!StudentPortal && StudentPortalPaths.Any(prefix => StartsWithSegment(value, prefix))) return true;
        if (!AssignmentAttachments && value.StartsWith(Prefix + "/", StringComparison.OrdinalIgnoreCase)
            && value.Contains("/attachments", StringComparison.OrdinalIgnoreCase)) return true;
        if (!Announcements && value.StartsWith(Prefix + "/", StringComparison.OrdinalIgnoreCase)
            && value.Contains("/announcements", StringComparison.OrdinalIgnoreCase)) return true;
        if (!GuardianPortal && IsGuardianPortalPath(value)) return true;
        if (!MessagingAvailable && value.StartsWith(Prefix + "/", StringComparison.OrdinalIgnoreCase)
            && (value.Contains("/conversations", StringComparison.OrdinalIgnoreCase)
                || value.Contains("/message-targets", StringComparison.OrdinalIgnoreCase))) return true;
        if (!MessageAttachmentsAvailable && value.StartsWith(Prefix + "/", StringComparison.OrdinalIgnoreCase)
            && value.Contains("/conversations/", StringComparison.OrdinalIgnoreCase)
            && value.Contains("/files", StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }

    private static bool IsGuardianPortalPath(string value) =>
        StartsWithSegment(value, Prefix + "/me/guardian")
        || StartsWithSegment(value, Prefix + "/me/guardian-invitations")
        || StartsWithSegment(value, PublicPrefix + "/guardian-invitations")
        || value.StartsWith(Prefix + "/workspaces/", StringComparison.OrdinalIgnoreCase)
            && value.Contains("/guardians/", StringComparison.OrdinalIgnoreCase)
            && (value.Contains("/invitation", StringComparison.OrdinalIgnoreCase)
                || value.EndsWith("/account", StringComparison.OrdinalIgnoreCase)
                || value.TrimEnd('/').EndsWith("/payer", StringComparison.OrdinalIgnoreCase)
                || value.Contains("/account/", StringComparison.OrdinalIgnoreCase));

    private static bool StartsWithSegment(string value, string prefix) =>
        value.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
        && (value.Length == prefix.Length || value[prefix.Length] == '/');
}

public static class CourseManagementFeatureGate
{
    /// <summary>Answers 404 for switched-off features before routing, the same answer as an unknown address.</summary>
    public static IApplicationBuilder UseCourseManagementFeatureGate(this IApplicationBuilder app, CourseManagementFeatures features) =>
        app.Use(async (context, next) =>
        {
            if (features.IsDisabledPath(context.Request.Path))
            {
                context.Response.StatusCode = StatusCodes.Status404NotFound;
                return;
            }
            await next(context);
        });
}
