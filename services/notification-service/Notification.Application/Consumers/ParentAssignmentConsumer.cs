using EduPlatform.Shared.Contracts.Events.Coaching;
using MassTransit;
using Notification.Application.Interfaces;
using Notification.Application.Messaging;
using Notification.Application.Services;

namespace Notification.Application.Consumers;

/// <summary>
/// User decision 17.12.2026: parents hear about a new, a graded and an overdue assignment of their child. It has its own
/// queue, so a failed parent lookup is retried without touching the student's notification.
/// </summary>
public sealed class ParentAssignmentConsumer(ICoachingNotificationDispatcher dispatcher, ICoachingParentRecipients parents) :
    IConsumer<AssignmentCreatedEvent>, IConsumer<AssignmentUpdatedEvent>, IConsumer<AssignmentGradedEvent>, IConsumer<AssignmentOverdueEvent>
{
    public const string NewType = "ParentAssignmentCreated", GradedType = "ParentAssignmentGraded", OverdueType = "ParentAssignmentOverdue";

    public Task Consume(ConsumeContext<AssignmentCreatedEvent> context) => SendAsync(MessageIds.Require(context), context.Message.StudentIds, NewType,
        child => CoachingNotificationTexts.ParentAssignmentNew(child, context.Message.Title, context.Message.DueDate), context.CancellationToken);

    /// <summary>Only the students this edit added: for their parents the assignment is new.</summary>
    public Task Consume(ConsumeContext<AssignmentUpdatedEvent> context) => SendAsync(MessageIds.Require(context), context.Message.AddedStudentIds ?? [], NewType,
        child => CoachingNotificationTexts.ParentAssignmentNew(child, context.Message.Title, context.Message.DueDate), context.CancellationToken);

    public Task Consume(ConsumeContext<AssignmentGradedEvent> context) => SendAsync(MessageIds.Require(context), [context.Message.StudentId], GradedType,
        child => CoachingNotificationTexts.ParentAssignmentGraded(child, context.Message.AssignmentTitle, context.Message.Score, context.Message.TeacherFeedback),
        context.CancellationToken);

    public Task Consume(ConsumeContext<AssignmentOverdueEvent> context) => SendAsync(context.Message.NoticeId, [context.Message.StudentId], OverdueType,
        child => CoachingNotificationTexts.ParentAssignmentOverdue(child, context.Message.Title, context.Message.DueDate), context.CancellationToken);

    private async Task SendAsync(Guid eventId, IReadOnlyCollection<Guid> students, string type,
        Func<string, CoachingNotificationTexts.Text> describe, CancellationToken ct)
    {
        if (students.Count == 0) return;
        foreach (var child in (await parents.GetAsync(students, ct)).GroupBy(x => x.StudentUserId))
        {
            var text = describe(child.First().StudentName);
            // One id per child: a parent of two children in the same assignment gets a notice for each.
            await dispatcher.SendAsync(MessageIds.Derive($"coaching-parent-assignment:{eventId:N}:{child.Key:N}"),
                child.Select(x => x.ParentUserId).Distinct().ToArray(), text.Title, text.Message, type, child.Key.ToString(), ct);
        }
    }
}
