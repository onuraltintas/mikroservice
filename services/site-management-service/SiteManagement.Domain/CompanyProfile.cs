namespace SiteManagement.Domain;

/// <summary>
/// Plan section 9: the company behind OnAl Site Takip as shown on the web site, e-mails, receipts and the app. One row;
/// the system admin edits every field in the admin panel.
/// </summary>
public sealed class CompanyProfile
{
    public static readonly Guid SingletonId = Guid.Parse("5a7e0000-0000-4000-8000-000000000001");

    public Guid Id { get; set; }
    public string BrandName { get; set; } = "OnAl Site Takip";
    public string LegalName { get; set; } = string.Empty;
    public string Domain { get; set; } = "onalsitetakip.com";
    public string? CompanyWebsite { get; set; }
    public string? Phone { get; set; }
    public string? SecondaryPhone { get; set; }
    public string? WhatsApp { get; set; }
    public string? Email { get; set; }
    public string? SupportEmail { get; set; }
    public string? Address { get; set; }
    public string? City { get; set; }
    public string? TaxOffice { get; set; }
    public string? TaxNumber { get; set; }
    public string? MersisNumber { get; set; }
    public string? KepAddress { get; set; }
    public string? LogoUrl { get; set; }
    public string? LogoDarkUrl { get; set; }
    public string? FaviconUrl { get; set; }
    public string? Instagram { get; set; }
    public string? LinkedIn { get; set; }
    public string? X { get; set; }
    public string? YouTube { get; set; }
    public string? Facebook { get; set; }
    public string? WorkingHours { get; set; }
    public Guid? UpdatedByUserId { get; set; }
    public DateTimeOffset UpdatedAtUtc { get; set; }
}
