using System.Security.Claims;
using Learning.Domain;

namespace Learning.API;

public static class LearningPolicies
{
    /// <summary>A student signed in to maxöğren.</summary>
    public const string Student = "LearningStudent";

    /// <summary>Editors and the system admin: topic packages.</summary>
    public const string Manager = "LearningManager";

    /// <summary>Teachers, kurs and kurum staff, in any product: assignments and reports for their own students.</summary>
    public const string Teacher = "LearningTeacher";
}

public static class LearningAccess
{
    public static bool HasUser(ClaimsPrincipal user) => UserId(user) is not null;

    public static Guid? UserId(ClaimsPrincipal user) =>
        Guid.TryParse(user.FindFirstValue("sub") ?? user.FindFirstValue(ClaimTypes.NameIdentifier), out var id) && id != Guid.Empty ? id : null;

    public static bool Has(ClaimsPrincipal user, string permission) =>
        user.IsInRole("SystemAdmin") || user.HasClaim("permission", permission);

    public static bool IsStudent(ClaimsPrincipal user) =>
        user.IsInRole("Student") && string.Equals(user.FindFirstValue("platform_product"), LearningProduct.Code, StringComparison.Ordinal);
}

public static class LearningEndpoints
{
    public const string Prefix = "/api/learning/v1";
    public const string InternalPrefix = "/internal/learning/v1";

    public static void MapLearningEndpoints(this WebApplication app)
    {
        // L0.4: the service answers only its health checks; the student, editor and teacher endpoints arrive with L1.
        app.MapGroup(Prefix).RequireAuthorization();
    }
}
