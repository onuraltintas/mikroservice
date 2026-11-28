using System.Globalization;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;
using SiteManagement.Application;
using SiteManagement.Domain;

namespace SiteManagement.Infrastructure.Reports;

public sealed record AuditPack(
    string SiteName, string? Address, DateOnly From, DateOnly To, DateTimeOffset CreatedAtUtc,
    IncomeExpenseReportDto IncomeExpense, TrialBalanceDto TrialBalance, BudgetActualDto? Budget,
    IReadOnlyList<UnitBalanceAgingDto> Aging, IReadOnlyList<ExpenseReportItemDto> Undocumented, IReadOnlyList<ReversalItemDto> Reversals,
    IReadOnlyList<string> LockedPeriods);

/// <summary>Plan section 6: the auditors' (denetim kurulu) report for a period, ready to sign for the general assembly.</summary>
public static class AuditReportPdf
{
    private const string Teal = "#0F766E", Ink = "#0F172A", Muted = "#475569", Line = "#E2E8F0", Soft = "#F1F5F9", Red = "#BE123C", Green = "#047857";
    private static readonly CultureInfo Tr = CultureInfo.GetCultureInfo("tr-TR");

    static AuditReportPdf() => QuestPDF.Settings.License = LicenseType.Community;

    public static string Money(long minor) => (minor / 100m).ToString("N2", Tr) + " TL";

    public static byte[] Build(AuditPack p) => Document.Create(container =>
    {
        container.Page(page =>
        {
            page.Size(PageSizes.A4);
            page.Margin(32);
            page.DefaultTextStyle(x => x.FontSize(9).FontColor(Ink));

            page.Header().Column(col =>
            {
                col.Item().Row(row =>
                {
                    row.RelativeItem().Column(c =>
                    {
                        c.Item().Text(p.SiteName).FontSize(16).Bold().FontColor(Teal);
                        if (!string.IsNullOrWhiteSpace(p.Address)) c.Item().Text(p.Address).FontColor(Muted);
                    });
                    row.ConstantItem(200).AlignRight().Column(c =>
                    {
                        c.Item().AlignRight().Text("Denetim Raporu").FontSize(13).Bold();
                        c.Item().AlignRight().Text($"{p.From:dd.MM.yyyy} – {p.To:dd.MM.yyyy}").FontColor(Muted);
                    });
                });
                col.Item().PaddingTop(6).LineHorizontal(1.5f).LineColor(Teal);
            });

            page.Content().PaddingVertical(12).Column(col =>
            {
                col.Spacing(14);
                var ie = p.IncomeExpense;
                col.Item().Row(row =>
                {
                    row.Spacing(8);
                    Card(row.RelativeItem(), "Tahakkuk", Money(ie.TotalAccruedMinorUnits), Ink);
                    Card(row.RelativeItem(), "Tahsilat", Money(ie.TotalCollectedMinorUnits), Green);
                    Card(row.RelativeItem(), "Gider", Money(ie.TotalExpenseMinorUnits), Red);
                    Card(row.RelativeItem(), "Net nakit", Money(ie.NetCashMinorUnits), ie.NetCashMinorUnits >= 0 ? Green : Red);
                });

                Section(col, "1. Gelir ve gider");
                col.Item().Row(row =>
                {
                    row.Spacing(10);
                    row.RelativeItem().Element(e => Table(e, ["Tahakkuk (borç türü)", "Adet", "Tutar"],
                        ie.Accrued.Select(l => new[] { l.Label, l.Count.ToString(Tr), Money(l.AmountMinorUnits) }), ["Toplam", "", Money(ie.TotalAccruedMinorUnits)]));
                    row.RelativeItem().Element(e => Table(e, ["Tahsilat (yöntem)", "Adet", "Tutar"],
                        ie.Collected.Select(l => new[] { l.Label, l.Count.ToString(Tr), Money(l.AmountMinorUnits) }), ["Toplam", "", Money(ie.TotalCollectedMinorUnits)]));
                });
                col.Item().Element(e => Table(e, ["Gider kategorisi", "Adet", "Tutar"],
                    ie.Expenses.Select(l => new[] { l.Label, l.Count.ToString(Tr), Money(l.AmountMinorUnits) }), ["Toplam", "", Money(ie.TotalExpenseMinorUnits)]));

                Section(col, "2. Kasa ve banka hesapları");
                col.Item().Element(e => Table(e, ["Hesap", "Dönem başı", "Giriş", "Çıkış", "Dönem sonu"],
                    ie.Accounts.Select(a => new[] { a.Name + (a.Iban is null ? "" : $"\n{a.Iban}"), Money(a.OpeningMinorUnits), Money(a.InMinorUnits), Money(a.OutMinorUnits), Money(a.ClosingMinorUnits) }),
                    ["Toplam", Money(ie.Accounts.Sum(a => a.OpeningMinorUnits)), Money(ie.Accounts.Sum(a => a.InMinorUnits)), Money(ie.Accounts.Sum(a => a.OutMinorUnits)), Money(ie.Accounts.Sum(a => a.ClosingMinorUnits))]));

                if (p.Budget is { Lines.Count: > 0 } b)
                {
                    Section(col, $"3. Bütçe ve gerçekleşen ({b.Year}, {b.AsOf:dd.MM.yyyy} itibarıyla)");
                    col.Item().Element(e => Table(e, ["Kalem", "Tür", "Bütçe", "Gerçekleşen", "Fark", "%"],
                        b.Lines.Select(l => new[] { l.Label, l.Kind == BudgetLineKind.Income ? "Gelir" : "Gider", Money(l.PlannedMinorUnits), Money(l.ActualMinorUnits),
                            Money(l.VarianceMinorUnits), l.RealizedPercent is { } r ? r.ToString("N1", Tr) : "—" }), null));
                }
                else Section(col, "3. Bütçe ve gerçekleşen — bu yıl için bütçe girilmemiş");

                Section(col, "4. Daire mizanı");
                var tb = p.TrialBalance;
                col.Item().Element(e => Table(e, ["Daire", "Sakin", "Devreden", "Borç", "Alacak", "Bakiye"],
                    tb.Rows.Select(r => new[] { $"{r.BlockName} / {r.UnitNumber}", r.Residents ?? "—", Money(r.OpeningMinorUnits), Money(r.DebitMinorUnits), Money(r.CreditMinorUnits), Money(r.ClosingMinorUnits) }),
                    ["Toplam", "", Money(tb.OpeningMinorUnits), Money(tb.DebitMinorUnits), Money(tb.CreditMinorUnits), Money(tb.ClosingMinorUnits)]));

                Section(col, $"5. Borç yaşlandırma ({p.CreatedAtUtc.ToOffset(TimeSpan.FromHours(3)):dd.MM.yyyy} itibarıyla)");
                var debtors = p.Aging.Where(a => a.BalanceMinorUnits > 0).OrderByDescending(a => a.MaxOverdueDays).ToList();
                if (debtors.Count == 0) col.Item().Text("Gecikmiş borç yok.").FontColor(Muted);
                else col.Item().Element(e => Table(e, ["Daire", "Sakin", "Bakiye", "En eski gecikme", "Grup"],
                    debtors.Select(a => new[] { $"{a.BlockName} / {a.UnitNumber}", a.PrimaryResidentName ?? "—", Money(a.BalanceMinorUnits), $"{a.MaxOverdueDays} gün", a.AgingBucket }), null));

                Section(col, "6. Belgesiz giderler");
                if (p.Undocumented.Count == 0) col.Item().Text("Dönemde belgesiz gider yok.").FontColor(Muted);
                else col.Item().Element(e => Table(e, ["Tarih", "Kategori", "Açıklama", "Gerekçe", "Tutar"],
                    p.Undocumented.Select(x => new[] { x.Date.ToString("dd.MM.yyyy"), x.Category, x.Title + (x.Reversed ? " (iptal)" : ""), x.NoDocumentReason ?? "—", Money(x.AmountMinorUnits) }),
                    ["Toplam", "", "", "", Money(p.Undocumented.Where(x => !x.Reversed).Sum(x => x.AmountMinorUnits))]));

                Section(col, "7. İptal ve düzeltme kayıtları");
                if (p.Reversals.Count == 0) col.Item().Text("Dönemde iptal kaydı yok.").FontColor(Muted);
                else col.Item().Element(e => Table(e, ["Tarih", "Tür", "Daire", "Açıklama", "Tutar"],
                    p.Reversals.Select(r => new[] { r.Date.ToString("dd.MM.yyyy"), r.Kind, r.UnitLabel ?? "—", r.Description, Money(r.AmountMinorUnits) }), null));

                col.Item().Text(p.LockedPeriods.Count == 0 ? "Kilitli dönem yok." : $"Kilitli dönemler: {string.Join(", ", p.LockedPeriods)}").FontColor(Muted);

                Section(col, "Denetim kurulu");
                col.Item().PaddingTop(4).Text("Yukarıdaki hesaplar defter kayıtları ve belgelerle karşılaştırılarak incelenmiştir.").FontColor(Muted);
                col.Item().PaddingTop(28).Row(row =>
                {
                    for (var i = 1; i <= 3; i++)
                        row.RelativeItem().Column(c =>
                        {
                            c.Item().PaddingHorizontal(8).LineHorizontal(0.75f).LineColor(Muted);
                            c.Item().AlignCenter().Text($"Denetçi {i} — ad, imza").FontColor(Muted);
                        });
                });
            });

            page.Footer().Row(row =>
            {
                row.RelativeItem().Text($"OnAl Site Takip · {p.CreatedAtUtc.ToOffset(TimeSpan.FromHours(3)):dd.MM.yyyy HH:mm} tarihinde değiştirilemez defterden üretildi").FontSize(7).FontColor(Muted);
                row.ConstantItem(80).AlignRight().Text(x =>
                {
                    x.DefaultTextStyle(s => s.FontSize(7).FontColor(Muted));
                    x.Span("Sayfa ");
                    x.CurrentPageNumber();
                    x.Span(" / ");
                    x.TotalPages();
                });
            });
        });
    }).GeneratePdf();

    private static void Card(IContainer container, string label, string value, string color) =>
        container.Border(1).BorderColor(Line).CornerRadius(6).Padding(8).Column(c =>
        {
            c.Item().Text(label).FontSize(8).FontColor(Muted);
            c.Item().Text(value).FontSize(12).Bold().FontColor(color);
        });

    private static void Section(ColumnDescriptor col, string title) =>
        col.Item().PaddingTop(4).Text(title).FontSize(11).Bold().FontColor(Teal);

    private static void Table(IContainer container, string[] headers, IEnumerable<string[]> rows, string[]? totals) =>
        container.Table(table =>
        {
            table.ColumnsDefinition(cols =>
            {
                for (var i = 0; i < headers.Length; i++)
                    if (i == 0 || headers[i] is "Sakin" or "Açıklama") cols.RelativeColumn(2); else cols.RelativeColumn();
            });
            bool Left(int i) => i == 0 || headers[i] is "Sakin" or "Açıklama" or "Kategori" or "Tür" or "Gerekçe" or "Daire" or "Grup";
            table.Header(h =>
            {
                for (var i = 0; i < headers.Length; i++)
                {
                    var cell = h.Cell().Background(Soft).Padding(4);
                    (Left(i) ? cell : cell.AlignRight()).Text(headers[i]).Bold().FontSize(8);
                }
            });
            foreach (var row in rows)
                for (var i = 0; i < row.Length; i++)
                {
                    var cell = table.Cell().BorderBottom(0.5f).BorderColor(Line).Padding(4);
                    (Left(i) ? cell : cell.AlignRight()).Text(row[i]);
                }
            if (totals is not null)
                for (var i = 0; i < totals.Length; i++)
                {
                    var cell = table.Cell().Background(Soft).Padding(4);
                    (i == 0 ? cell : cell.AlignRight()).Text(totals[i]).Bold();
                }
        });
}
