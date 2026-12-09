namespace Learning.Application;

/// <summary>
/// ADR-004 L2.4: a parent follows the child's maxöğren on the parent panel. Identity's authorize-read decides on every read
/// (a verified Mother, Father or Guardian link, both active, the child uses maxöğren and left it visible).
/// </summary>
public interface ILearningParentAccess
{
    Task<bool> CanReadAsync(Guid parentUserId, Guid studentUserId, CancellationToken cancellationToken);
}

/// <summary>The parent card: the child's report and assignments, read only.</summary>
public sealed record ParentLearningOverview(StudentReport Report, IReadOnlyList<MyAssignmentRow> Assignments);
