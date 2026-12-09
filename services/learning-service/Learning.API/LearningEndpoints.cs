using System.Security.Claims;
using Learning.Application;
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

    /// <summary>The signed-in user's id; the policies have already checked it is there.</summary>
    public static Guid Id(ClaimsPrincipal user) => UserId(user) ?? throw new InvalidOperationException("No user id.");
}

public static class LearningEndpoints
{
    public const string Prefix = "/api/learning/v1";
    public const string InternalPrefix = "/internal/learning/v1";

    public static void MapLearningEndpoints(this WebApplication app)
    {
        // ADR-004 L1.4: the student's catalog. A lesson or topic the student may not study answers 404, like one that is not there.
        var student = app.MapGroup(Prefix).RequireAuthorization(LearningPolicies.Student);
        student.MapGet("/catalog", (ClaimsPrincipal user, IStudentCatalog catalog, CancellationToken cancellationToken) =>
            catalog.GetCatalogAsync(LearningAccess.Id(user), cancellationToken));
        student.MapGet("/lessons/{lessonId:guid}", async (Guid lessonId, ClaimsPrincipal user, IStudentCatalog catalog, CancellationToken cancellationToken) =>
            await catalog.GetLessonAsync(LearningAccess.Id(user), lessonId, cancellationToken) is { } page ? Results.Ok(page) : Results.NotFound());
        student.MapGet("/topics/{topicId:guid}", async (Guid topicId, ClaimsPrincipal user, IStudentCatalog catalog, CancellationToken cancellationToken) =>
            await catalog.GetTopicAsync(LearningAccess.Id(user), topicId, cancellationToken) is { } page ? Results.Ok(page) : Results.NotFound());
        student.MapGet("/items/{itemId:guid}", async (Guid itemId, ClaimsPrincipal user, IStudentCatalog catalog, CancellationToken cancellationToken) =>
            await catalog.OpenItemAsync(LearningAccess.Id(user), itemId, cancellationToken) is { } item ? Results.Ok(item) : Results.NotFound());

        // ADR-004 L1.2: editors keep the topic packages and see which topics still lack content.
        var editor = app.MapGroup(Prefix + "/editor").RequireAuthorization(LearningPolicies.Manager);
        editor.MapGet("/lessons", (ITopicPackages packages, CancellationToken cancellationToken) => packages.ListLessonsAsync(cancellationToken));
        editor.MapGet("/lessons/{lessonId:guid}", async (Guid lessonId, ITopicPackages packages, CancellationToken cancellationToken) =>
            await packages.GetLessonAsync(lessonId, cancellationToken) is { } page ? Results.Ok(page) : Results.NotFound());
        editor.MapGet("/topics/{topicId:guid}", (Guid topicId, ITopicPackages packages, CancellationToken cancellationToken) =>
            packages.GetTopicAsync(topicId, cancellationToken));
        editor.MapPut("/topics/{topicId:guid}/package", (Guid topicId, SavePackageRequest request, ClaimsPrincipal user, ITopicPackages packages,
            CancellationToken cancellationToken) => packages.SaveAsync(topicId, request, LearningAccess.Id(user), cancellationToken));
        editor.MapPost("/topics/{topicId:guid}/package/publish", async (Guid topicId, PackageActionRequest request, ClaimsPrincipal user,
            ITopicPackages packages, CancellationToken cancellationToken) =>
            await packages.PublishAsync(topicId, request.Revision, LearningAccess.Id(user), cancellationToken) is { } view ? Results.Ok(view) : Results.NotFound());
        editor.MapPost("/topics/{topicId:guid}/package/unpublish", async (Guid topicId, PackageActionRequest request, ClaimsPrincipal user,
            ITopicPackages packages, CancellationToken cancellationToken) =>
            await packages.UnpublishAsync(topicId, request.Revision, LearningAccess.Id(user), cancellationToken) is { } view ? Results.Ok(view) : Results.NotFound());
    }
}
