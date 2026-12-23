using System.Globalization;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace SiteManagement.Infrastructure.Reports;

/// <summary>
/// 23.12.2026: the income and expense report for the board and the general assembly: income by charge type (charged and
/// collected), expenses by category month by month, cash and bank, and signature lines. Landscape when there are many months.
/// </summary>
public static class BoardReportPdf
{
    private const string Teal = "#0F766E", Ink = "#0F172A", Muted = "#475569", Line = "#E2E8F0", Soft = "#F1F5F9", Red = "#BE123C", Green = "#047857";
    private static readonly CultureInfo Tr = CultureInfo.GetCultureInfo("tr-TR");
    private static readonly string[] MonthNames = ["Ocak", "Şubat", "Mart", "Nisan", "Mayıs", "Haziran", "Temmuz", "Ağustos", "Eylül", "Ekim", "Kasım", "Aralık"];

    /// <summary>The widest month table that still reads on a page; longer periods show category totals only.</summary>
    public const int MaxMonthColumns = 12;

    static BoardReportPdf() => QuestPDF.Settings.License = LicenseType.Community;

    /// <summary>"2026-03" → "Mart 2026".</summary>
    public static string MonthLabel(string yearMonth) =>
        yearMonth.Length == 7 && int.TryParse(yearMonth[5..], out var m) && m is >= 1 and <= 12 ? $"{MonthNames[m - 1]} {yearMonth[..4]}" : yearMonth;

    private static string Money(long minor) => (minor / 100m).ToString("N2", Tr);
    private static string Short(long minor) => minor == 0 ? "—" : (minor / 100m).ToString("N0", Tr);

    public static byte[] Build(BoardReportDto r) => Document.Create(container =>
    {
        var monthly = r.Months.Count is > 1 and <= MaxMonthColumns;
        container.Page(page =>
        {
            page.Size(monthly && r.Months.Count > 4 ? PageSizes.A4.Landscape() : PageSizes.A4);
            page.Margin(28);
            page.DefaultTextStyle(x => x.FontSize(9).FontColor(Ink));

            page.Header().Column(col =>
            {
                col.Item().Row(row =>
                {
                    row.RelativeItem().Column(c =>
                    {
                        c.Item().Text(r.SiteName).FontSize(16).Bold().FontColor(Teal);
                        if (!string.IsNullOrWhiteSpace(r.Address)) c.Item().Text(r.Address).FontColor(Muted);
                    });
                    row.ConstantItem(220).AlignRight().Column(c =>
                    {
                        c.Item().AlignRight().Text("Gelir-Gider Raporu").FontSize(13).Bold();
                        c.Item().AlignRight().Text($"{r.From:dd.MM.yyyy} – {r.To:dd.MM.yyyy}").FontColor(Muted);
                    });
                });
                col.Item().PaddingTop(6).LineHorizontal(1.5f).LineColor(Teal);
            });

            page.Content().PaddingVertical(12).Column(col =>
            {
                col.Spacing(14);
                col.Item().Row(row =>
                {
                    row.Spacing(8);
                    Card(row.RelativeItem(), "Tahakkuk", Money(r.TotalAccruedMinorUnits) + " TL", Ink);
                    Card(row.RelativeItem(), "Tahsilat", Money(r.TotalCollectedMinorUnits) + " TL", Green);
                    Card(row.RelativeItem(), "Gider", Money(r.TotalExpenseMinorUnits) + " TL", Red);
                    Card(row.RelativeItem(), "Net nakit", Money(r.NetCashMinorUnits) + " TL", r.NetCashMinorUnits >= 0 ? Green : Red);
                });

                Section(col, "1. Gelir (borç türüne göre)");
                var income = r.Income.Select(l => new[] { l.Label, Money(l.AccruedMinorUnits), Money(l.CollectedMinorUnits) }).ToList();
                if (r.UnallocatedMinorUnits > 0) income.Add(["Avans (henüz borca dağıtılmamış)", "—", Money(r.UnallocatedMinorUnits)]);
                if (income.Count == 0) col.Item().Text("Dönemde gelir kaydı yok.").FontColor(Muted);
                else col.Item().Element(e => Table(e, ["Borç türü", "Tahakkuk (TL)", "Tahsil edilen (TL)"], income,
                    ["Toplam", Money(r.TotalAccruedMinorUnits), Money(r.TotalCollectedMinorUnits)], wideFirst: 3));
                col.Item().Text("Tahakkuk: dönemde yazılan borçlar. Tahsil edilen: dönemde yapılan ödemelerin karşıladığı borç türü.").FontSize(7.5f).FontColor(Muted);

                Section(col, monthly ? "2. Gider (kategoriye ve aya göre)" : "2. Gider (kategoriye göre)");
                if (r.Expenses.Count == 0) col.Item().Text("Dönemde gider kaydı yok.").FontColor(Muted);
                else if (monthly)
                    col.Item().Element(e => Table(e, ["Kategori", .. r.Months.Select(m => MonthLabel(m).Replace(' ', '\n')), "Toplam"],
                        r.Expenses.Select(l => (string[])[l.Category, .. l.Months.Select(Short), Money(l.TotalMinorUnits)]),
                        ["Toplam", .. r.ExpenseMonthTotals.Select(Short), Money(r.TotalExpenseMinorUnits)], wideFirst: 3, small: r.Months.Count > 6));
                else
                {
                    col.Item().Element(e => Table(e, ["Kategori", "Tutar (TL)"], r.Expenses.Select(l => new[] { l.Category, Money(l.TotalMinorUnits) }),
                        ["Toplam", Money(r.TotalExpenseMinorUnits)], wideFirst: 3));
                    if (r.Months.Count > MaxMonthColumns) col.Item().Text("Ay ay dağılım Excel dosyasındadır.").FontSize(7.5f).FontColor(Muted);
                }

                Section(col, "3. Kasa ve banka hesapları");
                col.Item().Element(e => Table(e, ["Hesap", "Dönem başı", "Giriş", "Çıkış", "Dönem sonu"],
                    r.Accounts.Select(a => new[] { a.Name + (a.Iban is null ? "" : $"\n{a.Iban}"), Money(a.OpeningMinorUnits), Money(a.InMinorUnits), Money(a.OutMinorUnits), Money(a.ClosingMinorUnits) }),
                    ["Toplam", Money(r.Accounts.Sum(a => a.OpeningMinorUnits)), Money(r.Accounts.Sum(a => a.InMinorUnits)), Money(r.Accounts.Sum(a => a.OutMinorUnits)), Money(r.Accounts.Sum(a => a.ClosingMinorUnits))], wideFirst: 2));

                col.Item().PaddingTop(30).Row(row =>
                {
                    foreach (var who in new[] { "Hazırlayan (yönetici)", "Yönetim kurulu", "Denetim kurulu" })
                        row.RelativeItem().Column(c =>
                        {
                            c.Item().PaddingHorizontal(10).LineHorizontal(0.75f).LineColor(Muted);
                            c.Item().AlignCenter().Text($"{who} — ad, imza").FontColor(Muted);
                        });
                });
            });

            page.Footer().Row(row =>
            {
                row.RelativeItem().Text($"OnAl Site Takip · {r.CreatedAtUtc.ToOffset(TimeSpan.FromHours(3)):dd.MM.yyyy HH:mm} tarihinde değiştirilemez defterden üretildi · Tutarlar TL").FontSize(7).FontColor(Muted);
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

    private static void Section(ColumnDescriptor col, string title) =>
        col.Item().PaddingTop(4).Text(title).FontSize(11).Bold().FontColor(Teal);

    private static void Card(IContainer c, string label, string value, string color) =>
        c.Background(Soft).Padding(8).Column(x =>
        {
            x.Item().Text(label).FontSize(8).FontColor(Muted);
            x.Item().Text(value).FontSize(12).Bold().FontColor(color);
        });

    private static void Table(IContainer c, string[] headers, IEnumerable<string[]> rows, string[]? totals, float wideFirst = 2, bool small = false) =>
        c.DefaultTextStyle(s => s.FontSize(small ? 7.5f : 9)).Table(table =>
        {
            table.ColumnsDefinition(cols =>
            {
                for (var i = 0; i < headers.Length; i++)
                    if (i == 0) cols.RelativeColumn(wideFirst); else cols.RelativeColumn();
            });
            table.Header(h =>
            {
                for (var i = 0; i < headers.Length; i++)
                {
                    var cell = h.Cell().Background(Soft).Padding(4);
                    (i == 0 ? cell : cell.AlignRight()).Text(headers[i]).Bold();
                }
            });
            foreach (var row in rows)
                for (var i = 0; i < row.Length; i++)
                {
                    var cell = table.Cell().BorderBottom(0.5f).BorderColor(Line).Padding(4);
                    (i == 0 ? cell : cell.AlignRight()).Text(row[i]);
                }
            if (totals is not null)
                for (var i = 0; i < totals.Length; i++)
                {
                    var cell = table.Cell().Background(Soft).Padding(4);
                    (i == 0 ? cell : cell.AlignRight()).Text(totals[i]).Bold();
                }
        });
}
