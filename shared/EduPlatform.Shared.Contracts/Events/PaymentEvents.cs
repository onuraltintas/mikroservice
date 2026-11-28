namespace EduPlatform.Shared.Contracts.Events;

/// <summary>
/// 28.11.2026: the shared payment service finished a card payment (verified with the provider). <paramref name="Reference"/>
/// is the product's own id it started the payment with; the product closes its debts on Succeeded. Sent once per payment;
/// consumers still treat a repeat as already done.
/// </summary>
public sealed record PaymentCheckoutCompletedV1(Guid CheckoutId, string App, string OwnerId, string Reference, bool Succeeded,
    long AmountMinorUnits, long PaidMinorUnits, string Provider, string? ExternalReference, string? FailureReason, DateTimeOffset CompletedAtUtc);
