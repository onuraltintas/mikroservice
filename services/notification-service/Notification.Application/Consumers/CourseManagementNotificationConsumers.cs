using EduPlatform.Shared.Contracts.Events.CourseManagement;
using MassTransit;
using Notification.Application.Messaging;
using Notification.Application.Configuration;
using Notification.Application.Interfaces;

namespace Notification.Application.Consumers;

public sealed class CourseManagementLessonScheduledConsumer(ICourseManagementNotificationDispatcher dispatcher)
    : IConsumer<CourseManagementLessonScheduledV1>
{
    public Task Consume(ConsumeContext<CourseManagementLessonScheduledV1> context)
    {
        var message = context.Message;
        return CourseManagementDelivery.DispatchAsync(context, () => dispatcher.SendAsync(
            MessageIds.Require(context), message.StudentUserIds,
            "Yeni ders planlandı", $"Dersin {TurkeyTime.Format(message.StartsAt)} tarihinde planlandı.",
            "CourseManagement.LessonScheduled", message.LessonId.ToString(), context.CancellationToken));
    }
}

public sealed class CourseManagementLessonRescheduledConsumer(ICourseManagementNotificationDispatcher dispatcher)
    : IConsumer<CourseManagementLessonRescheduledV1>
{
    public Task Consume(ConsumeContext<CourseManagementLessonRescheduledV1> context)
    {
        var message = context.Message;
        return CourseManagementDelivery.DispatchAsync(context, () => dispatcher.SendAsync(
            MessageIds.Require(context), message.StudentUserIds,
            "Ders saati değişti", $"Dersin yeni saati: {TurkeyTime.Format(message.StartsAt)}.",
            "CourseManagement.LessonRescheduled", message.LessonId.ToString(), context.CancellationToken));
    }
}

public sealed class CourseManagementLessonCancelledConsumer(ICourseManagementNotificationDispatcher dispatcher)
    : IConsumer<CourseManagementLessonCancelledV1>
{
    public Task Consume(ConsumeContext<CourseManagementLessonCancelledV1> context)
    {
        var message = context.Message;
        return CourseManagementDelivery.DispatchAsync(context, () => dispatcher.SendAsync(
            MessageIds.Require(context), message.StudentUserIds,
            "Ders iptal edildi", $"{TurkeyTime.Format(message.StartsAt)} tarihindeki ders iptal edildi.",
            "CourseManagement.LessonCancelled", message.LessonId.ToString(), context.CancellationToken));
    }
}

public sealed class CourseManagementAssignmentPublishedConsumer(ICourseManagementNotificationDispatcher dispatcher)
    : IConsumer<CourseManagementAssignmentPublishedV1>
{
    public Task Consume(ConsumeContext<CourseManagementAssignmentPublishedV1> context)
    {
        var message = context.Message;
        return CourseManagementDelivery.DispatchAsync(context, () => dispatcher.SendAsync(
            MessageIds.Require(context), message.StudentUserIds,
            $"Yeni ödev: {message.Title}", $"Son teslim: {TurkeyTime.Format(message.DueAt)}.",
            "CourseManagement.AssignmentPublished", message.AssignmentId.ToString(), context.CancellationToken));
    }
}

public sealed class CourseManagementAssignmentSubmittedConsumer(ICourseManagementNotificationDispatcher dispatcher)
    : IConsumer<CourseManagementAssignmentSubmittedV1>
{
    public Task Consume(ConsumeContext<CourseManagementAssignmentSubmittedV1> context)
    {
        var message = context.Message;
        return CourseManagementDelivery.DispatchAsync(context, () => dispatcher.SendAsync(
            MessageIds.Require(context), [message.TeacherUserId], "Ödev teslim edildi",
            "Bir öğrenci ödevini gönderdi. Teslimi kurs panelinden inceleyebilirsin.",
            "CourseManagement.AssignmentSubmitted", message.AssignmentId.ToString(), context.CancellationToken));
    }
}

public sealed class CourseManagementAssignmentReviewedConsumer(ICourseManagementNotificationDispatcher dispatcher)
    : IConsumer<CourseManagementAssignmentReviewedV1>
{
    public Task Consume(ConsumeContext<CourseManagementAssignmentReviewedV1> context)
    {
        var message = context.Message;
        return CourseManagementDelivery.DispatchAsync(context, () => dispatcher.SendAsync(
            MessageIds.Require(context), [message.StudentUserId], "Ödev değerlendirildi",
            "Puan ve geri bildirimi kurs panelinden görebilirsin.",
            "CourseManagement.AssignmentReviewed", message.AssignmentId.ToString(), context.CancellationToken));
    }
}

/// <summary>Veli planı Aşama 5 (18.12.2026): a new message for a teacher, the institution or a guardian; never its text.</summary>
public sealed class CourseManagementMessageReceivedConsumer(ICourseManagementNotificationDispatcher dispatcher)
    : IConsumer<CourseManagementMessageReceivedV1>
{
    public Task Consume(ConsumeContext<CourseManagementMessageReceivedV1> context)
    {
        var message = context.Message;
        if (message.RecipientUserIds is not { Count: > 0 }) return Task.CompletedTask;
        return CourseManagementDelivery.DispatchAsync(context, () => dispatcher.SendAsync(
            MessageIds.Require(context), message.RecipientUserIds.Distinct().ToArray(), "Yeni mesajınız var",
            "Mesajı maxkampüs'te okuyup yanıtlayabilirsiniz.",
            "CourseManagement.MessageReceived", message.ConversationId.ToString(), context.CancellationToken));
    }
}

/// <summary>
/// Veli planı Aşama 6 (18.12.2026): a lesson change, new or reviewed assignment, absence or announcement for a student's
/// guardians. Course Management wrote the text; each guardian's choices decide app, e-mail and phone.
/// </summary>
public sealed class CourseManagementGuardianNoticeConsumer(ICourseManagementNotificationDispatcher dispatcher)
    : IConsumer<CourseManagementGuardianNoticeV1>
{
    private static readonly HashSet<string> Kinds = new(StringComparer.Ordinal)
        { "LessonChanged", "AssignmentNew", "AssignmentReviewed", "Absence", "Announcement" };

    public Task Consume(ConsumeContext<CourseManagementGuardianNoticeV1> context)
    {
        var message = context.Message;
        if (!Kinds.Contains(message.Kind) || message.RecipientUserIds is not { Count: > 0 }
            || string.IsNullOrWhiteSpace(message.Title) || string.IsNullOrWhiteSpace(message.Body)) return Task.CompletedTask;
        return CourseManagementDelivery.DispatchAsync(context, () => dispatcher.SendAsync(
            MessageIds.Require(context), message.RecipientUserIds.Distinct().ToArray(), Trim(message.Title, 200), Trim(message.Body, 1000),
            $"CourseManagement.Guardian{message.Kind}", message.RelatedEntityId, context.CancellationToken));
    }

    private static string Trim(string value, int max) => value.Length <= max ? value : value[..max];
}

public sealed class CourseManagementPaymentRecordedConsumer(ICourseManagementNotificationDispatcher dispatcher)
    : IConsumer<CourseManagementPaymentRecordedV1>
{
    public Task Consume(ConsumeContext<CourseManagementPaymentRecordedV1> context)
    {
        var message = context.Message;
        return CourseManagementDelivery.DispatchAsync(context, () => dispatcher.SendAsync(
            MessageIds.Require(context), [message.StudentUserId], "Kurs finans özeti güncellendi",
            "Bakiye ve kalan paket hakların güncellendi.",
            "CourseManagement.PaymentRecorded", null, context.CancellationToken));
    }
}

public sealed class CourseManagementReminderDueConsumer(ICourseManagementNotificationDispatcher dispatcher)
    : IConsumer<CourseManagementReminderDueV1>
{
    public Task Consume(ConsumeContext<CourseManagementReminderDueV1> context)
    {
        var message = context.Message;
        var reminder = message.ReminderType switch
        {
            "Lesson" => ("Yaklaşan dersin", $"Dersin {TurkeyTime.Format(message.TargetAt)} tarihinde.",
                "CourseManagement.LessonReminder"),
            "Assignment" => ("Ödev teslim zamanı yaklaşıyor", $"Ödevinin son teslim zamanı {TurkeyTime.Format(message.TargetAt)}.",
                "CourseManagement.AssignmentReminder"),
            "InstallmentUpcoming" => ("Yaklaşan vade", "Kurs finans özetinde yaklaşan bir vade var. Güncel bakiyeni kurs panelinden görebilirsin.",
                "CourseManagement.InstallmentUpcomingReminder"),
            "InstallmentDue" => ("Bugünkü vade", "Kurs finans özetinde bugün bir vade bulunuyor. Güncel bakiyeni kurs panelinden görebilirsin.",
                "CourseManagement.InstallmentDueReminder"),
            // Mobil personel planı M4 (23.12.2026): to the teacher, half an hour after the lesson.
            "AttendanceMissing" => ("Yoklaması alınmamış dersiniz var", $"{TurkeyTime.Format(message.TargetAt)} tarihinde biten dersin yoklaması henüz alınmadı.",
                "CourseManagement.AttendanceReminder"),
            _ => throw new InvalidOperationException($"Unsupported course-management reminder type: {message.ReminderType}.")
        };

        return CourseManagementDelivery.DispatchAsync(context, () => dispatcher.SendAsync(
            MessageIds.Require(context), [message.RecipientUserId],
            reminder.Item1, reminder.Item2, reminder.Item3, message.RelatedEntityId, context.CancellationToken));
    }
}

file static class CourseManagementDelivery
{
    public static async Task DispatchAsync<T>(ConsumeContext<T> context, Func<Task> dispatch) where T : class
    {
        await dispatch();
        CourseManagementEventDeliveryMetrics.RecordDeliveryDelay(context.SentTime);
    }
}
