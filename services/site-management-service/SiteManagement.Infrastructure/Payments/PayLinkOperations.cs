using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SiteManagement.Domain;
using SiteManagement.Infrastructure.Notifications;

namespace SiteManagement.Infrastructure.Payments;

public sealed record PayLinkCharge(Guid Id, string Description, DateOnly DueDate, long RemainingMinorUnits, bool Overdue, bool CardPayable);

public sealed record PayLinkAccount(string Name, string? BankName, string? Iban, string? AccountHolderName);

public sealed record PayLinkDto(
    string SiteName, string UnitLabel, string PersonName, IReadOnlyList<PayLinkCharge> Charges, long TotalMinorUnits, long CardPayableMinorUnits,
    bool CardEnabled, decimal CommissionPercent, bool CommissionPassedToResident, IReadOnlyList<PayLinkAccount> Accounts, bool ContactStopped);

public sealed record PayLinkStartRequest(IReadOnlyList<Guid>? ChargeIds);

/// <summary>
/// 14.12.2026: a resident's personal payment link, sent in reminders to people who have no app account. Whoever holds
/// the link sees that person's open charges (names shortened), can pay the card-payable ones, sees the site's bank
/// accounts, and can stop the SMS and e-mail messages. Links expire after 60 days; a new one comes with every message.
/// </summary>
public sealed class PayLinkOperations(SiteManagementDbContext db, CardPaymentOperations card, TimeProvider time)
{
    private DateTimeOffset Now => time.GetUtcNow();
    private DateOnly Today => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(Now, TimeZoneInfo.FindSystemTimeZoneById("Europe/Istanbul")).DateTime);

    private async Task<(PaymentLink Link, UnitOccupancy Person)?> ResolveAsync(string token, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(token) || token.Length is < 8 or > 64) return null;
        var hash = NotificationOperations.HashToken(token.Trim());
        var link = await db.PaymentLinks.FirstOrDefaultAsync(l => l.TokenHash == hash, ct);
        if (link is null || link.ExpiresAtUtc < Now) return null;
        var person = await db.UnitOccupancies.FirstOrDefaultAsync(o => o.Id == link.OccupancyId && o.PropertyId == link.PropertyId, ct);
        return person is null ? null : (link, person);
    }

    /// <summary>"Mehmet Yılmaz" → "Mehmet Y." — enough for the person to recognise themselves, little for anyone else.</summary>
    public static string ShortName(string fullName)
    {
        var parts = fullName.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return parts.Length <= 1 ? fullName : $"{string.Join(' ', parts[..^1])} {parts[^1][0]}.";
    }

    private IQueryable<Charge> OpenCharges(PaymentLink link) =>
        db.Charges.AsNoTracking().Where(c => c.PropertyId == link.PropertyId && c.UnitOccupancyId == link.OccupancyId
            && (c.Status == ChargeStatus.Open || c.Status == ChargeStatus.PartiallyPaid)
            && db.ChargeBatches.Any(b => b.Id == c.BatchId && b.Status == ChargeBatchStatus.Published));

    public async Task<PayLinkDto?> GetAsync(string token, CancellationToken ct)
    {
        if (await ResolveAsync(token, ct) is not { } found) return null;
        var (link, person) = found;
        link.LastOpenedAtUtc = Now;
        await db.SaveChangesAsync(ct);

        var property = await db.Properties.AsNoTracking().FirstAsync(p => p.Id == link.PropertyId, ct);
        var unit = await db.Units.AsNoTracking().Include(u => u.Block).FirstAsync(u => u.Id == person.UnitId, ct);
        var cardTypes = await db.ChargeTypes.AsNoTracking().Where(t => t.PropertyId == link.PropertyId && t.CardPayable).Select(t => t.Id).ToListAsync(ct);
        var today = Today;
        var charges = (await OpenCharges(link).OrderBy(c => c.DueDate).ToListAsync(ct))
            .Select(c => new PayLinkCharge(c.Id, c.Description, c.DueDate, c.AmountMinorUnits - c.PaidMinorUnits, c.DueDate < today, cardTypes.Contains(c.ChargeTypeId)))
            .ToList();
        var settings = await db.PropertyCardSettings.AsNoTracking().FirstOrDefaultAsync(s => s.PropertyId == link.PropertyId && s.IsEnabled, ct);
        var accounts = await db.FinancialAccounts.AsNoTracking()
            .Where(a => a.PropertyId == link.PropertyId && a.IsActive && a.ShowToResidents && a.Iban != null)
            .Select(a => new PayLinkAccount(a.Name, a.BankName, a.Iban, a.AccountHolderName)).ToListAsync(ct);
        return new PayLinkDto(property.Name, $"{unit.Block?.Name} / {unit.UnitNumber}", ShortName(person.FullName), charges,
            charges.Sum(c => c.RemainingMinorUnits), charges.Where(c => c.CardPayable).Sum(c => c.RemainingMinorUnits),
            settings is not null, settings?.CommissionPercent ?? 0, settings?.PassCommissionToResident ?? false, accounts, person.NoContact);
    }

    public async Task<CardPaymentStartDto?> StartCardAsync(string token, PayLinkStartRequest req, string ip, string webBase, CancellationToken ct)
    {
        if (await ResolveAsync(token, ct) is not { } found) return null;
        var (link, person) = found;
        var fullName = person.FullName.Trim();
        var space = fullName.LastIndexOf(' ');
        var phone = NotificationOperations.SmsPhone(person.PhoneNumber);
        var buyer = new CardBuyer(space > 0 ? fullName[..space] : fullName, space > 0 ? fullName[(space + 1)..] : "-",
            person.Email is { Length: > 3 } e && e.Contains('@') ? e : "sakin@onalsitetakip.com", phone is null ? "+900000000000" : $"+90{phone}", ip);
        return await card.StartForAsync(link.PropertyId, person.UnitId, [person.Id], req.ChargeIds, null, buyer,
            id => $"{webBase.TrimEnd('/')}/o/{token.Trim()}?odeme={id}", ct);
    }

    /// <summary>The result of a card payment started from this link (and only such a payment).</summary>
    public async Task<CardPaymentStatusDto?> StatusAsync(string token, Guid intentId, CancellationToken ct)
    {
        if (await ResolveAsync(token, ct) is not { } found) return null;
        var (link, _) = found;
        var intent = await db.PaymentIntents.AsNoTracking().FirstOrDefaultAsync(i => i.Id == intentId && i.PropertyId == link.PropertyId && i.PayerUserId == null, ct);
        if (intent is null) return null;
        var ids = JsonSerializer.Deserialize<List<Guid>>(intent.ChargeIdsJson) ?? [];
        if (!await db.Charges.AnyAsync(c => ids.Contains(c.Id) && c.UnitOccupancyId == link.OccupancyId, ct)) return null;
        return await card.GetStatusAsync(link.PropertyId, intentId, Guid.Empty, seesAll: true, ct);
    }

    /// <summary>The person asks for no more SMS and e-mail from the site; the manager sees it on the resident record.</summary>
    public async Task<bool> StopAsync(string token, CancellationToken ct)
    {
        if (await ResolveAsync(token, ct) is not { } found) return false;
        var (link, person) = found;
        if (!person.NoContact)
        {
            person.NoContact = true;
            db.AuditLogEntries.Add(new AuditLogEntry
            {
                Id = Guid.NewGuid(), PropertyId = link.PropertyId, ActorUserId = Guid.Empty, Action = "ContactStoppedByResident",
                EntityType = nameof(UnitOccupancy), EntityId = person.Id.ToString(), CreatedAtUtc = Now
            });
            await db.SaveChangesAsync(ct);
        }
        return true;
    }
}
