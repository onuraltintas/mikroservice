using System.Globalization;
using Microsoft.EntityFrameworkCore;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;
using SiteManagement.Domain;

namespace SiteManagement.Infrastructure;

public interface ISitePdfReportService
{
    Task<byte[]?> GenerateFinanceAuditReportPdfAsync(Guid propertyId, CancellationToken ct);
    Task<byte[]?> GeneratePaymentReceiptPdfAsync(Guid propertyId, Guid ledgerEntryId, CancellationToken ct);
}

public sealed class QuestPdfReportService(
    SiteManagementDbContext db,
    ISiteManagementFinanceOperations financeOps,
    ISiteManagementPhase3Operations phase3Ops,
    TimeProvider timeProvider) : ISitePdfReportService
{
    static QuestPdfReportService()
    {
        QuestPDF.Settings.License = LicenseType.Community;
    }

    public async Task<byte[]?> GenerateFinanceAuditReportPdfAsync(Guid propertyId, CancellationToken ct)
    {
        var prop = await db.Properties.AsNoTracking().FirstOrDefaultAsync(p => p.Id == propertyId, ct);
        if (prop is null) return null;

        var summary = await financeOps.GetFinanceSummaryAsync(propertyId, ct);
        var today = DateOnly.FromDateTime(timeProvider.GetUtcNow().UtcDateTime);
        var balances = await phase3Ops.GetUnitBalancesWithAgingAsync(propertyId, today, ct);

        var tr = new CultureInfo("tr-TR");
        string Money(long minor) => $"₺ {(minor / 100m).ToString("N2", tr)}";

        var doc = Document.Create(container =>
        {
            container.Page(page =>
            {
                page.Size(PageSizes.A4);
                page.Margin(32);
                page.DefaultTextStyle(x => x.FontSize(10).FontColor("#0F172A"));

                page.Header().Column(col =>
                {
                    col.Item().Text(prop.Name).FontSize(18).Bold().FontColor("#0F766E");
                    col.Item().Text($"Gelir-Gider, Mizan ve Denetim Raporu · Tarih: {today:dd.MM.yyyy}").FontSize(10).FontColor("#475569");
                    col.Item().PaddingTop(6).LineHorizontal(1.5f).LineColor("#0F766E");
                });

                page.Content().PaddingVertical(14).Column(col =>
                {
                    col.Spacing(12);

                    col.Item().Row(row =>
                    {
                        row.Spacing(10);
                        row.RelativeItem().Border(1).BorderColor("#E2E8F0").Padding(10).Column(c =>
                        {
                            c.Item().Text("Kasa & Banka").FontSize(9).FontColor("#475569");
                            c.Item().Text(Money(summary.TotalCashAndBankMinorUnits)).FontSize(13).Bold().FontColor("#0F766E");
                        });
                        row.RelativeItem().Border(1).BorderColor("#E2E8F0").Padding(10).Column(c =>
                        {
                            c.Item().Text("Toplam Tahsilat").FontSize(9).FontColor("#475569");
                            c.Item().Text(Money(summary.TotalCollectedMinorUnits)).FontSize(13).Bold().FontColor("#059669");
                        });
                        row.RelativeItem().Border(1).BorderColor("#E2E8F0").Padding(10).Column(c =>
                        {
                            c.Item().Text("Toplam Harcama").FontSize(9).FontColor("#475569");
                            c.Item().Text(Money(summary.TotalExpenseMinorUnits)).FontSize(13).Bold().FontColor("#BE123C");
                        });
                        row.RelativeItem().Border(1).BorderColor("#E2E8F0").Padding(10).Column(c =>
                        {
                            c.Item().Text("Belge Durumu").FontSize(9).FontColor("#475569");
                            c.Item().Text($"{summary.DocumentedExpenseCount} Fişli / {summary.UndocumentedExpenseCount} Belgesiz").FontSize(11).Bold();
                        });
                    });

                    col.Item().Text("Daire Bazlı Mizan & Yaşlandırma").FontSize(12).Bold();
                    col.Item().Table(table =>
                    {
                        table.ColumnsDefinition(cols =>
                        {
                            cols.ConstantColumn(65);
                            cols.RelativeColumn(2);
                            cols.RelativeColumn();
                            cols.RelativeColumn();
                            cols.RelativeColumn();
                            cols.ConstantColumn(75);
                        });

                        table.Header(h =>
                        {
                            foreach (var title in new[] { "Daire", "Sakin", "Tahakkuk", "Ödeme", "Bakiye", "Durum" })
                                h.Cell().Background("#F1F5F9").Padding(6).Text(title).Bold().FontSize(9);
                        });

                        foreach (var b in balances)
                        {
                            table.Cell().BorderBottom(1).BorderColor("#E2E8F0").Padding(5).Text($"{b.BlockName}-{b.UnitNumber}");
                            table.Cell().BorderBottom(1).BorderColor("#E2E8F0").Padding(5).Text(b.PrimaryResidentName ?? "—");
                            table.Cell().BorderBottom(1).BorderColor("#E2E8F0").Padding(5).Text(Money(b.TotalAssessedMinorUnits));
                            table.Cell().BorderBottom(1).BorderColor("#E2E8F0").Padding(5).Text(Money(b.TotalPaidMinorUnits));
                            table.Cell().BorderBottom(1).BorderColor("#E2E8F0").Padding(5).Text(Money(b.BalanceMinorUnits)).Bold();
                            table.Cell().BorderBottom(1).BorderColor("#E2E8F0").Padding(5).Text(b.AgingBucket);
                        }
                    });
                });

                page.Footer().AlignCenter().Text(x =>
                {
                    x.Span("Site Yönetimi Platformu · Değiştirilemez Muhasebe Defteri Çıktısı · Sayfa ");
                    x.CurrentPageNumber();
                });
            });
        });

        return doc.GeneratePdf();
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
