using EduPlatform.Shared.Contracts.Events;
using MassTransit;

namespace SiteManagement.Infrastructure.Payments;

/// <summary>28.11.2026: the shared payment service's verified card result; only "site-takip" payments are applied here.</summary>
public sealed class PaymentCheckoutCompletedConsumer(CardPaymentOperations cards) : IConsumer<PaymentCheckoutCompletedV1>
{
    public const string Queue = "site-management-payment-checkout-completed";

    public async Task Consume(ConsumeContext<PaymentCheckoutCompletedV1> context)
    {
        if (context.Message.App != PaymentServiceClient.App) return;
        await cards.ApplyResultAsync(context.Message, context.CancellationToken);
    }
}
