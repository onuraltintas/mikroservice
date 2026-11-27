using System.Globalization;
using Microsoft.EntityFrameworkCore;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;
using SiteManagement.Domain;

namespace SiteManagement.Infrastructure;

public interface ISitePdfReportService
{
    Task<byte[]?> GeneratePaymentReceiptPdfAsync(Guid propertyId, Guid ledgerEntryId, CancellationToken ct);
}

public sealed class QuestPdfReportService(
    SiteManagementDbContext db,
    TimeProvider timeProvider) : ISitePdfReportService
{
    static QuestPdfReportService()
    {
        QuestPDF.Settings.License = LicenseType.Community;
    }

    public async Task<byte[]?> GeneratePaymentReceiptPdfAsync(Guid propertyId, Guid ledgerEntryId, CancellationToken ct)
    {
        var prop = await db.Properties.AsNoTracking().FirstOrDefaultAsync(p => p.Id == propertyId, ct);
        var entry = await db.LedgerEntries.AsNoTracking()
            .FirstOrDefaultAsync(e => e.Id == ledgerEntryId && e.PropertyId == propertyId && e.EntryType == LedgerEntryType.PaymentCredit, ct);
        if (prop is null || entry is null) return null;

        var tr = new CultureInfo("tr-TR");
        var amountText = $"₺ {(entry.AmountMinorUnits / 100m).ToString("N2", tr)}";

        var doc = Document.Create(container =>
        {
            container.Page(page =>
            {
                page.Size(PageSizes.A5.Landscape());
                page.Margin(28);
                page.DefaultTextStyle(x => x.FontSize(10).FontColor("#0F172A"));

                page.Content().Border(1.5f).BorderColor("#0F766E").Padding(18).Column(col =>
                {
                    col.Spacing(8);
                    col.Item().Row(r =>
                    {
                        r.RelativeItem().Text(prop.Name).FontSize(16).Bold().FontColor("#0F766E");
                        r.ConstantItem(140).AlignRight().Text("TAHSİLAT MAKBUZU").FontSize(12).Bold();
                    });
                    col.Item().LineHorizontal(1).LineColor("#CBD5E1");
                    col.Item().Text($"Makbuz No: {entry.Id.ToString("N")[..12].ToUpperInvariant()}");
                    col.Item().Text($"Tarih: {entry.EntryDate:dd.MM.yyyy}");
                    col.Item().Text($"Ödeme Kanalı: {entry.PaymentMethod}");
                    col.Item().Text($"Açıklama: {entry.Description}");
                    col.Item().PaddingTop(8).Background("#F0FDFA").Padding(10).Row(r =>
                    {
                        r.RelativeItem().Text("Tahsil Edilen Tutar").Bold();
                        r.ConstantItem(160).AlignRight().Text(amountText).FontSize(15).Bold().FontColor("#0F766E");
                    });
                });
            });
        });

        return doc.GeneratePdf();
    }
}
