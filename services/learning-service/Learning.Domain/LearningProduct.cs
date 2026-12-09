namespace Learning.Domain;

/// <summary>maxöğren (ADR-004): names shared by the service, the token and billing.</summary>
public static class LearningProduct
{
    /// <summary>The product in the access token (<c>platform_product</c>) and in billing.</summary>
    public const string Code = "learning";

    /// <summary>Editors and admins: topic packages and the content-missing list.</summary>
    public const string ManagePermission = "Permissions.Learning.Manage";

    /// <summary>Teachers, kurs and kurum staff: assignments, follow-up and class reports for their own students.</summary>
    public const string TeachPermission = "Permissions.Learning.Teach";
}
