using Microsoft.EntityFrameworkCore;
using Site.Infrastructure;

namespace Site.API;

/// <summary>What a site's contact page shows; an empty field is left off the page.</summary>
public sealed record ContactDetailsView(string? Email, string? Phone, string? Address, string? WorkingHours, string? MapUrl);

/// <summary>
/// One row as the admin edits it. On a site's row an empty field means "use the shared one" and a Hide flag keeps the field
/// off that site; the shared row has no Hide flags.
/// </summary>
public sealed record ContactDetailsRequest(
    string? Email, string? Phone, string? Address, string? WorkingHours, string? MapUrl,
    bool HideEmail = false, bool HidePhone = false, bool HideAddress = false, bool HideWorkingHours = false, bool HideMapUrl = false);

public sealed record ContactDetailsRow(
    string Key, string? Email, string? Phone, string? Address, string? WorkingHours, string? MapUrl,
    bool HideEmail, bool HidePhone, bool HideAddress, bool HideWorkingHours, bool HideMapUrl, DateTime? UpdatedAt);

/// <summary>A site's own row and what its page shows with the shared row applied.</summary>
public sealed record ContactDetailsSite(string Site, ContactDetailsRow Own, ContactDetailsView Shown);

public sealed record ContactDetailsAdminView(ContactDetailsRow Shared, IReadOnlyList<ContactDetailsSite> Sites);

/// <summary>
/// 29.11.2026: the contact details (e-mail, phone, address, working hours, map link) of the four sites. The admin fills them
/// once for all sites and, where a site differs, fills or hides a field on that site only.
/// </summary>
public sealed class SiteContactDetailsService(SiteDbContext db, TimeProvider clock)
{
    private static readonly string[] SiteOrder = [SiteRules.Eduivme, SiteRules.Maxkampus, SiteRules.Maxkoc, SiteRules.MasterHizliOkuma];

    public async Task<ContactDetailsView> GetShownAsync(string site, CancellationToken cancellationToken)
    {
        var rows = await db.ContactDetails.AsNoTracking()
            .Where(item => item.Key == SiteRules.SharedContactKey || item.Key == site)
            .ToListAsync(cancellationToken);
        return Resolve(rows.FirstOrDefault(item => item.Key == SiteRules.SharedContactKey), rows.FirstOrDefault(item => item.Key == site));
    }

    public async Task<ContactDetailsAdminView> GetAdminAsync(CancellationToken cancellationToken)
    {
        var rows = await db.ContactDetails.AsNoTracking().ToDictionaryAsync(item => item.Key, cancellationToken);
        rows.TryGetValue(SiteRules.SharedContactKey, out var shared);
        var sites = SiteOrder.Select(site =>
        {
            rows.TryGetValue(site, out var own);
            return new ContactDetailsSite(site, ToRow(site, own), Resolve(shared, own));
        }).ToList();
        return new ContactDetailsAdminView(ToRow(SiteRules.SharedContactKey, shared), sites);
    }

    /// <summary>Saves the shared row ("shared") or one site's row, then answers with the whole picture for the preview.</summary>
    public async Task<ContactDetailsAdminView> SaveAsync(string key, Guid adminId, ContactDetailsRequest request, CancellationToken cancellationToken)
    {
        if (key != SiteRules.SharedContactKey && !SiteRules.FormSites.Contains(key)) throw SiteRequestException.NotFound("Bu site bulunamadı.");
        var shared = key == SiteRules.SharedContactKey;
        var errors = new Dictionary<string, string[]>();
        var email = Optional(request.Email);
        if (email is not null)
        {
            if (email.Length > SiteRules.ContactEmailLength || SiteForms.NormalizeEmail(email) is not { } normalized)
                errors["email"] = ["Geçerli bir e-posta adresi yazın."];
            else email = normalized;
        }
        var phone = Optional(request.Phone);
        if (phone is not null && !IsPhone(phone))
            errors["phone"] = ["Telefonu rakamlarla yazın; boşluk, +, ( ) ve - kullanılabilir (örnek: +90 212 000 00 00)."];
        var address = Optional(request.Address, multiline: true);
        if (address is { Length: > SiteRules.ContactAddressLength }) errors["address"] = [$"Adres en çok {SiteRules.ContactAddressLength} karakter olabilir."];
        var hours = Optional(request.WorkingHours, multiline: true);
        if (hours is { Length: > SiteRules.ContactHoursLength }) errors["workingHours"] = [$"Çalışma saatleri en çok {SiteRules.ContactHoursLength} karakter olabilir."];
        var map = Optional(request.MapUrl);
        if (map is not null && !IsMapLink(map))
            errors["mapUrl"] = ["Google Haritalar, Yandex Haritalar, Apple Haritalar ya da OpenStreetMap'ten kopyaladığınız https bağlantısını yapıştırın."];
        if (errors.Count > 0) throw new SiteRequestException(400, "Bilgiler kaydedilemedi; işaretli alanları düzeltin.", errors);

        var row = await db.ContactDetails.FirstOrDefaultAsync(item => item.Key == key, cancellationToken);
        if (row is null)
        {
            row = new SiteContactDetails { Key = key };
            db.ContactDetails.Add(row);
        }
        row.Email = email;
        row.Phone = phone;
        row.Address = address;
        row.WorkingHours = hours;
        row.MapUrl = map;
        row.HideEmail = !shared && request.HideEmail;
        row.HidePhone = !shared && request.HidePhone;
        row.HideAddress = !shared && request.HideAddress;
        row.HideWorkingHours = !shared && request.HideWorkingHours;
        row.HideMapUrl = !shared && request.HideMapUrl;
        row.UpdatedAt = clock.GetUtcNow().UtcDateTime;
        row.UpdatedByUserId = adminId;
        await db.SaveChangesAsync(cancellationToken);
        return await GetAdminAsync(cancellationToken);
    }

    public static ContactDetailsView Resolve(SiteContactDetails? shared, SiteContactDetails? own) => new(
        Pick(own?.HideEmail, own?.Email, shared?.Email),
        Pick(own?.HidePhone, own?.Phone, shared?.Phone),
        Pick(own?.HideAddress, own?.Address, shared?.Address),
        Pick(own?.HideWorkingHours, own?.WorkingHours, shared?.WorkingHours),
        Pick(own?.HideMapUrl, own?.MapUrl, shared?.MapUrl));

    private static string? Pick(bool? hidden, string? own, string? shared) =>
        hidden == true ? null : !string.IsNullOrWhiteSpace(own) ? own : string.IsNullOrWhiteSpace(shared) ? null : shared;

    private static ContactDetailsRow ToRow(string key, SiteContactDetails? row) => new(
        key, row?.Email, row?.Phone, row?.Address, row?.WorkingHours, row?.MapUrl,
        row?.HideEmail ?? false, row?.HidePhone ?? false, row?.HideAddress ?? false, row?.HideWorkingHours ?? false, row?.HideMapUrl ?? false,
        row?.UpdatedAt);

    /// <summary>Trims, drops control characters (line breaks stay where the field may have them) and turns empty into null.</summary>
    private static string? Optional(string? value, bool multiline = false)
    {
        if (value is null) return null;
        var kept = new string(value.Replace("\r\n", "\n").Where(c => !char.IsControl(c) || (multiline && c == '\n')).ToArray()).Trim();
        if (multiline)
            kept = string.Join('\n', kept.Split('\n').Select(line => line.Trim()).Where(line => line.Length > 0));
        return kept.Length == 0 ? null : kept;
    }

    public static bool IsPhone(string phone) =>
        phone.Length <= SiteRules.ContactPhoneLength
        && phone.All(c => char.IsAsciiDigit(c) || c is ' ' or '+' or '(' or ')' or '-' or '.')
        && phone.Count(char.IsAsciiDigit) is >= 7 and <= 15
        && phone.IndexOf('+') is -1 or 0;

    public static bool IsMapLink(string url) =>
        url.Length <= SiteRules.UrlLength
        && Uri.TryCreate(url, UriKind.Absolute, out var uri)
        && uri.Scheme == Uri.UriSchemeHttps
        && string.IsNullOrEmpty(uri.UserInfo)
        && uri.IsDefaultPort
        && SiteRules.MapHosts.Contains(uri.Host)
        && !url.Any(char.IsWhiteSpace);
}
