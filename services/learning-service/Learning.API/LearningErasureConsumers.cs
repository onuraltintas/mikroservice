using EduPlatform.Shared.Contracts.Events.Privacy;
using Learning.Infrastructure;
using MassTransit;

namespace Learning.API;

/// <summary>
/// ADR-004 L1.9: maxöğren in the account-erasure chain. Identity asks first (dry run) and then orders the erasure; both
/// answers go back as events. Erasing twice is harmless, so a redelivered message needs no inbox.
/// </summary>
public sealed class LearningErasureAssessmentConsumer(LearningPrivacy privacy, TimeProvider clock) : IConsumer<PersonalDataErasureAssessmentRequestedV1>
{
    public const string ServiceName = "Learning";

    public async Task Consume(ConsumeContext<PersonalDataErasureAssessmentRequestedV1> context)
    {
        if (context.Message.Scope != PersonalDataScope.Account) return;
        var counts = await privacy.CountAsync(context.Message.SubjectUserId, context.CancellationToken);
        var completion = new PersonalDataErasureAssessmentCompletedV1(Guid.NewGuid(), context.Message.RequestId, context.Message.SubjectUserId,
            ServiceName, CanProceed: true, HasActiveLegalHold: false, AssignmentCount: 0, AttachmentCount: 0,
            ExamResultCount: counts["TestSessions"], GoalCount: 0, SessionCount: 0, AgreementCount: 0, clock.GetUtcNow().UtcDateTime, counts);
        await context.Publish(completion, publish =>
        {
            publish.MessageId = completion.EventId;
            publish.CorrelationId = context.Message.RequestId;
        }, context.CancellationToken);
    }
}

public sealed class LearningErasureExecutionConsumer(LearningPrivacy privacy, TimeProvider clock) : IConsumer<PersonalDataErasureExecutionRequestedV1>
{
    public async Task Consume(ConsumeContext<PersonalDataErasureExecutionRequestedV1> context)
    {
        if (context.Message.Scope != PersonalDataScope.Account) return;
        var deleted = await privacy.EraseAsync(context.Message.SubjectUserId, context.CancellationToken);
        var completion = new PersonalDataErasureExecutionCompletedV1(Guid.NewGuid(), context.Message.RequestId,
            LearningErasureAssessmentConsumer.ServiceName, deleted, clock.GetUtcNow().UtcDateTime);
        await context.Publish(completion, publish =>
        {
            publish.MessageId = completion.EventId;
            publish.CorrelationId = context.Message.RequestId;
        }, context.CancellationToken);
    }
}
