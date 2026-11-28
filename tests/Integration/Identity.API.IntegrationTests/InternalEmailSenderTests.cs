using FluentAssertions;
using Microsoft.AspNetCore.Mvc;
using Notification.API.Controllers;
using Notification.Application.Interfaces;
using Notification.Domain.Entities;

namespace Identity.API.IntegrationTests;

/// <summary>
/// 28.11.2026: the sites' forms and newsletters (site-service) queue e-mails with their own sender name, the team's reply
/// address and a one-click way out. Bad values are refused; without them the e-mail is queued as before.
/// </summary>
public sealed class InternalEmailSenderTests
{
    private static InternalEmailController.QueueEmailRequest Request(string? name = null, string? replyTo = null, string? leave = null) =>
        new(Guid.NewGuid(), "SiteNewsletterCampaign", "test-okur@example.com", "Bülten", "<p>Metin</p>", null, name, replyTo, leave);

    [Fact]
    public async Task The_sender_name_reply_address_and_way_out_are_kept()
    {
        var queue = new RecordingQueue();
        var controller = new InternalEmailController(queue, null!);

        var result = await controller.QueueEmail(Request("maxkoç", "test-ekip@example.com", "https://maxkoc.com/coaching/newsletter/unsubscribe?token=abc"));

        result.Should().BeOfType<AcceptedResult>();
        var queued = queue.Messages.Should().ContainSingle().Subject;
        queued.Sender.Should().Be(new EmailSender("maxkoç", "test-ekip@example.com", "https://maxkoc.com/coaching/newsletter/unsubscribe?token=abc"));
    }

    [Fact]
    public async Task Without_them_the_email_is_queued_as_before()
    {
        var queue = new RecordingQueue();
        var result = await new InternalEmailController(queue, null!).QueueEmail(Request());

        result.Should().BeOfType<AcceptedResult>();
        queue.Messages.Should().ContainSingle().Which.Sender.Should().BeNull();
    }

    [Theory]
    [InlineData("Ad\r\nBcc: x@example.com", null, null)]
    [InlineData("<maxkoç>", null, null)]
    [InlineData(null, "eposta-degil", null)]
    [InlineData(null, null, "http://maxkoc.com/cik")]
    [InlineData(null, null, "javascript:alert(1)")]
    public async Task Bad_sender_values_are_refused(string? name, string? replyTo, string? leave)
    {
        var queue = new RecordingQueue();
        var result = await new InternalEmailController(queue, null!).QueueEmail(Request(name, replyTo, leave));

        result.Should().BeOfType<BadRequestObjectResult>();
        queue.Messages.Should().BeEmpty();
    }

    private sealed class RecordingQueue : IEmailDeliveryQueue
    {
        public List<(string Recipient, EmailSender? Sender)> Messages { get; } = [];

        public Task QueueAsync(Guid messageId, string consumerType, string recipient, string subject, string body,
            Guid? subjectUserId = null, CancellationToken cancellationToken = default)
        {
            Messages.Add((recipient, null));
            return Task.CompletedTask;
        }

        public Task QueueFromAsync(Guid messageId, string consumerType, string recipient, string subject, string body,
            EmailSender sender, CancellationToken cancellationToken = default)
        {
            Messages.Add((recipient, sender));
            return Task.CompletedTask;
        }
    }
}
