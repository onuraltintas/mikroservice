using System.Text.RegularExpressions;

namespace Payment.Domain;

/// <summary>
/// 28.11.2026: the shared payment service. A product (its key, e.g. "site-takip") and an owner inside it (Site Takip: a site)
/// keep their own card acquirer account; the money goes to that account, never through OnAl.
/// </summary>
public static partial class PaymentKeys
{
    [GeneratedRegex("^[a-z0-9][a-z0-9-]{1,39}$")]
    private static partial Regex AppPattern();

    public static bool IsValidApp(string? app) => app is not null && AppPattern().IsMatch(app);

    public static bool IsValidOwner(string? owner) => !string.IsNullOrWhiteSpace(owner) && owner.Length <= 80 && owner.All(c => char.IsLetterOrDigit(c) || c is '-' or '_' or '.');

    public static readonly string[] Providers = ["iyzico", "paytr"];
}

public sealed class MerchantAccount
{
    public Guid Id { get; set; }
    public string App { get; set; } = string.Empty;
    public string OwnerId { get; set; } = string.Empty;
    public string Provider { get; set; } = "iyzico";
    public bool Enabled { get; set; }
    public bool TestMode { get; set; } = true;
    /// <summary>iyzico API key or PayTR merchant id (not secret).</summary>
    public string? MerchantIdOrApiKey { get; set; }
    public string? ProtectedSecret { get; set; }
    public string? ProtectedSalt { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public DateTime UpdatedAtUtc { get; set; }

    public bool IsComplete => !string.IsNullOrWhiteSpace(MerchantIdOrApiKey) && ProtectedSecret is not null && (Provider != "paytr" || ProtectedSalt is not null);
}

public enum CheckoutStatus
{
    Pending = 1,
    Succeeded = 2,
    Failed = 3
}

/// <summary>One card payment attempt. The product's own id (<see cref="Reference"/>) is unique per product, so a retried start opens nothing new.</summary>
public sealed class Checkout
{
    public Guid Id { get; set; }
    public string App { get; set; } = string.Empty;
    public string OwnerId { get; set; } = string.Empty;
    public string Reference { get; set; } = string.Empty;
    public string Provider { get; set; } = string.Empty;
    public long AmountMinorUnits { get; set; }
    public string Currency { get; set; } = "TRY";
    public string Description { get; set; } = string.Empty;
    public CheckoutStatus Status { get; set; } = CheckoutStatus.Pending;
    public string? CheckoutUrl { get; set; }
    public string? ProviderToken { get; set; }
    public string? ExternalReference { get; set; }
    public long PaidMinorUnits { get; set; }
    public string? FailureReason { get; set; }
    /// <summary>Where the payer's browser goes back to (the product's result page).</summary>
    public string ReturnUrl { get; set; } = string.Empty;
    public DateTime CreatedAtUtc { get; set; }
    public DateTime? CompletedAtUtc { get; set; }
}
