using System.Globalization;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;
using SiteManagement.Application.GeneralMeetings;
using SiteManagement.Domain;

namespace SiteManagement.Infrastructure.GeneralMeetings;

public sealed record CallPack(string SiteName, string? Address, MeetingDto Meeting, string? ManagerName, DateOnly LetterDate);

public sealed record DeliveryRow(int No, Guid UnitId, string Block, string UnitNumber, string OwnerNames, string Platform, string? DeliveredOn, string? ReceivedBy);

public sealed record DeliveryPack(string SiteName, MeetingDto Meeting, IReadOnlyList<DeliveryRow> Rows);

public sealed record HazirunRow(int No, Guid UnitId, string Block, string UnitNumber, string OwnerNames, decimal? LandShare, string? ProxyName);

public sealed record HazirunPack(string SiteName, MeetingDto Meeting, IReadOnlyList<HazirunRow> Rows, bool ShowLandShare);

public sealed record MinutesPack(string SiteName, MeetingDto Meeting, AttendanceDto Attendance, IReadOnlyList<DecisionDto> Decisions, IReadOnlyList<HazirunRow> Signers);

/// <summary>19.12.2026: the general assembly's five printed documents (A4, Turkish), meant to be signed on paper.</summary>
public static class GeneralMeetingPdf
{
    private const string Ink = "#0F172A", Muted = "#475569", Line = "#94A3B8", Soft = "#E2E8F0";
    private static readonly CultureInfo Tr = CultureInfo.GetCultureInfo("tr-TR");
    private const float RowHeight = 31; // about 11 mm, room for a signature

    static GeneralMeetingPdf() => QuestPDF.Settings.License = LicenseType.Community;

    public static string When(DateTimeOffset at) => GeneralMeetingOperations.Local(at).ToString("dd.MM.yyyy dddd, 'saat' HH:mm", Tr);

    public static string Share(decimal share) => share.ToString("0.######", Tr);

    private static byte[] Render(string siteName, string title, Action<ColumnDescriptor> body) => Document.Create(container =>
        container.Page(page =>
        {
            page.Size(PageSizes.A4);
            page.MarginHorizontal(36);
            page.MarginVertical(30);
            page.DefaultTextStyle(x => x.FontSize(10).FontColor(Ink));
            page.Header().AlignCenter().Column(c =>
            {
                c.Item().AlignCenter().Text(siteName.ToUpper(Tr)).FontSize(13).Bold();
                c.Item().AlignCenter().Text(MeetingTexts.Board).FontSize(11).Bold();
                c.Item().AlignCenter().PaddingTop(2).Text(title).FontSize(11).Bold();
                c.Item().PaddingTop(6).LineHorizontal(1).LineColor(Ink);
            });
            page.Content().PaddingTop(10).Column(col =>
            {
                col.Spacing(6);
                body(col);
            });
            page.Footer().Row(row =>
            {
                row.RelativeItem().Text($"{siteName} · {title.ToLower(Tr)}").FontSize(7).FontColor(Muted);
                row.ConstantItem(80).AlignRight().Text(x =>
                {
                    x.DefaultTextStyle(s => s.FontSize(7).FontColor(Muted));
                    x.Span("Sayfa ");
                    x.CurrentPageNumber();
                    x.Span(" / ");
                    x.TotalPages();
                });
            });
        })).GeneratePdf();

    private static void MeetingLines(ColumnDescriptor col, MeetingDto m)
    {
        col.Item().Text(t => { t.Span("Toplantı türü: "); t.Span($"{MeetingTexts.KindText(m.Kind)} Genel Kurul").Bold(); });
        col.Item().Text(t => { t.Span("1. toplantı: "); t.Span(When(m.FirstAt)).Bold(); t.Span("   Yeri: "); t.Span(m.FirstPlace).Bold(); });
        if (m.SecondAt is { } second)
            col.Item().Text(t =>
            {
                t.Span("Çoğunluk sağlanamazsa 2. toplantı: "); t.Span(When(second)).Bold();
                t.Span("   Yeri: "); t.Span(m.SecondPlace ?? m.FirstPlace).Bold();
            });
    }

    private static void SignatureBlock(ColumnDescriptor col, params string[] roles) =>
        col.Item().PaddingTop(16).Row(row =>
        {
            row.Spacing(12);
            foreach (var role in roles)
                row.RelativeItem().Column(c =>
                {
                    c.Item().Text(role).Bold();
                    c.Item().PaddingTop(6).Text("Adı soyadı: ..............................");
                    c.Item().PaddingTop(6).Text("İmza: .....................................");
                });
        });

    private static IContainer Head(IContainer c) => c.Background(Soft).Border(0.5f).BorderColor(Line).Padding(4).AlignMiddle();

    private static IContainer Cell(IContainer c) => c.Border(0.5f).BorderColor(Line).MinHeight(RowHeight).PaddingHorizontal(4).AlignMiddle();

    public static byte[] Call(CallPack p) => Render(p.SiteName, "GENEL KURUL TOPLANTI ÇAĞRISI", col =>
    {
        var m = p.Meeting;
        col.Item().AlignRight().Text(p.LetterDate.ToString("dd.MM.yyyy", Tr));
        col.Item().PaddingTop(4).Text("Sayın Kat Malikimiz,");
        col.Item().Text($"{p.SiteName} kat malikleri kurulunun {MeetingTexts.KindText(m.Kind).ToLower(Tr)} genel kurul toplantısı aşağıda belirtilen tarih, saat ve yerde yapılacaktır.");
        col.Item().PaddingTop(4).Text(t => { t.Span("Tarih ve saat: "); t.Span(When(m.FirstAt)).Bold(); });
        col.Item().Text(t => { t.Span("Yer: "); t.Span(m.FirstPlace).Bold(); });
        if (m.SecondAt is { } second)
        {
            col.Item().PaddingTop(4).Text(MeetingTexts.SecondMeetingLine);
            col.Item().Text(t => { t.Span("İkinci toplantı: "); t.Span(When(second)).Bold(); t.Span(", "); t.Span(m.SecondPlace ?? m.FirstPlace).Bold(); });
        }
        col.Item().PaddingTop(8).Text("GÜNDEM").Bold();
        foreach (var item in m.Agenda) col.Item().PaddingLeft(10).Text($"{item.Order}. {item.Title}");
        if (!string.IsNullOrWhiteSpace(m.CallText)) col.Item().PaddingTop(8).Text(m.CallText);
        col.Item().PaddingTop(8).Text(MeetingTexts.CallClosing);
        col.Item().PaddingTop(8).Text("Saygılarımızla,");
        col.Item().PaddingTop(18).AlignRight().Width(220).Column(c =>
        {
            c.Item().AlignCenter().Text("Yönetici").Bold();
            c.Item().AlignCenter().Text(p.ManagerName ?? "Adı soyadı: ..............................");
            c.Item().PaddingTop(16).AlignCenter().Text("İmza");
        });
        if (p.Address is not null) col.Item().PaddingTop(12).Text(p.Address).FontSize(8).FontColor(Muted);
    });

    public static byte[] DeliveryList(DeliveryPack p) => Render(p.SiteName, "GENEL KURUL TOPLANTI ÇAĞRISI TEBLİĞ / TESLİM İMZA LİSTESİ", col =>
    {
        MeetingLines(col, p.Meeting);
        col.Item().PaddingTop(4).Text(MeetingTexts.DeliveryStatement);
        col.Item().Text(MeetingTexts.DeliveryNote).FontSize(8).FontColor(Muted);
        col.Item().PaddingTop(4).Table(table =>
        {
            table.ColumnsDefinition(c =>
            {
                c.ConstantColumn(26); c.ConstantColumn(40); c.ConstantColumn(40); c.RelativeColumn(3); c.RelativeColumn(2);
                c.RelativeColumn(2); c.RelativeColumn(3); c.RelativeColumn(2);
            });
            table.Header(h =>
            {
                foreach (var title in new[] { "Sıra", "Blok", "Daire", "Kat maliki", "Platformdan", "Teslim tarihi", "Teslim alan (ad soyad / yakınlık)", "İmza" })
                    h.Cell().Element(Head).AlignCenter().Text(title).FontSize(8).Bold();
            });
            foreach (var r in p.Rows)
            {
                table.Cell().Element(Cell).AlignCenter().Text(r.No.ToString(Tr));
                table.Cell().Element(Cell).AlignCenter().Text(r.Block);
                table.Cell().Element(Cell).AlignCenter().Text(r.UnitNumber);
                table.Cell().Element(Cell).Text(r.OwnerNames);
                table.Cell().Element(Cell).AlignCenter().Text(r.Platform).FontSize(8);
                table.Cell().Element(Cell).AlignCenter().Text(r.DeliveredOn ?? "");
                table.Cell().Element(Cell).Text(r.ReceivedBy ?? "");
                table.Cell().Element(Cell).Text("");
            }
        });
        col.Item().PaddingTop(14).ShowEntire().Column(c =>
        {
            c.Item().Text("Tebliğ eden (Yönetici)").Bold();
            c.Item().PaddingTop(6).Text("Adı soyadı: ..............................................     Tarih: ....../....../..........     İmza: ..............................");
        });
    });

    public static byte[] Hazirun(HazirunPack p) => Render(p.SiteName, "GENEL KURUL HAZİRUN CETVELİ", col =>
    {
        MeetingLines(col, p.Meeting);
        col.Item().PaddingTop(4).Table(table =>
        {
            var headers = new List<string> { "Sıra", "Blok", "Daire", "Kat maliki" };
            if (p.ShowLandShare) headers.Add("Arsa payı");
            headers.AddRange(["Vekil (adı soyadı)", "İmza"]);
            table.ColumnsDefinition(c =>
            {
                c.ConstantColumn(26); c.ConstantColumn(40); c.ConstantColumn(40); c.RelativeColumn(3);
                if (p.ShowLandShare) c.ConstantColumn(56);
                c.RelativeColumn(3); c.RelativeColumn(2);
            });
            table.Header(h => { foreach (var title in headers) h.Cell().Element(Head).AlignCenter().Text(title).FontSize(8).Bold(); });
            foreach (var r in p.Rows)
            {
                table.Cell().Element(Cell).AlignCenter().Text(r.No.ToString(Tr));
                table.Cell().Element(Cell).AlignCenter().Text(r.Block);
                table.Cell().Element(Cell).AlignCenter().Text(r.UnitNumber);
                table.Cell().Element(Cell).Text(r.OwnerNames);
                if (p.ShowLandShare) table.Cell().Element(Cell).AlignCenter().Text(r.LandShare is > 0 ? Share(r.LandShare.Value) : "—");
                table.Cell().Element(Cell).Text(r.ProxyName ?? "");
                table.Cell().Element(Cell).Text("");
            }
        });
        col.Item().PaddingTop(6).Text(p.ShowLandShare
            ? $"Toplam: {p.Rows.Count} bağımsız bölüm, arsa payı toplamı {Share(p.Rows.Sum(r => r.LandShare ?? 0))}"
            : $"Toplam: {p.Rows.Count} bağımsız bölüm").Bold();
        col.Item().ShowEntire().Element(e => e.Column(c => SignatureBlock(c, "Toplantı Başkanı", "Yazman", "Yazman")));
    });

    public static byte[] Proxy(string siteName, MeetingDto m, HazirunRow? unit) => Render(siteName, "VEKÂLETNAME", col =>
    {
        col.Item().Text(t => { t.Span("Site: "); t.Span(siteName).Bold(); });
        col.Item().Text(t => { t.Span("Blok / Daire: "); t.Span(unit is null ? ".................... / ...................." : $"{unit.Block} / {unit.UnitNumber}").Bold(); });
        col.Item().Text(t => { t.Span("Kat maliki: "); t.Span(unit?.OwnerNames ?? "..............................................................").Bold(); });
        col.Item().PaddingTop(6).Element(e => e.Column(c => MeetingLines(c, m)));
        col.Item().PaddingTop(10).Text(MeetingTexts.ProxyBody);
        col.Item().PaddingTop(14).Text("Vekilin adı soyadı: ..............................................................");
        col.Item().PaddingTop(24).Row(row =>
        {
            row.RelativeItem().Text("Tarih: ....../....../..........");
            row.RelativeItem().AlignRight().Column(c =>
            {
                c.Item().AlignCenter().Text("Vekâlet veren kat maliki").Bold();
                c.Item().PaddingTop(20).AlignCenter().Text("İmza");
            });
        });
    });

    public static byte[] Minutes(MinutesPack p) => Render(p.SiteName, "GENEL KURUL TOPLANTI TUTANAĞI", col =>
    {
        var m = p.Meeting;
        var second = m.HeldSession == MeetingSession.Second && m.SecondAt is not null;
        col.Item().Text(t => { t.Span("Toplantı türü: "); t.Span($"{MeetingTexts.KindText(m.Kind)} Genel Kurul").Bold(); });
        col.Item().Text(t =>
        {
            t.Span(second ? "Toplantı (2. toplantı): " : "Toplantı: ");
            t.Span(When(second ? m.SecondAt!.Value : m.FirstAt)).Bold();
            t.Span("   Yeri: "); t.Span(second ? m.SecondPlace ?? m.FirstPlace : m.FirstPlace).Bold();
        });
        if (m.ChairName is not null) col.Item().Text($"Toplantı başkanı: {m.ChairName}");
        if (m.SecretaryNames is not null) col.Item().Text($"Yazman: {m.SecretaryNames}");

        var a = p.Attendance;
        var q = a.Quorum;
        if (a.Marked)
        {
            var inPerson = a.Rows.Count(r => r.Presence == Presence.InPerson);
            var byProxy = a.Rows.Count(r => r.Presence == Presence.ByProxy);
            col.Item().PaddingTop(4).Text($"Toplam {a.Rows.Count} bağımsız bölümden {inPerson} bölüm maliki bizzat, {byProxy} bölüm maliki vekâleten toplantıya katılmıştır. " +
                $"Katılan kat maliki sayısı {q.People} / {q.PeopleTotal}" + (q.Share is { } s ? $", arsa payı {Share(s)} / {Share(q.ShareTotal ?? 0)}." : "."));
        }
        if (second) col.Item().Text(MeetingTexts.SecondMeetingNoQuorum).FontColor(Muted);
        if (!a.ShowLandShare) col.Item().Text(MeetingTexts.QuorumByHeadsOnly).FontSize(8).FontColor(Muted);

        col.Item().PaddingTop(8).Text("GÜNDEM MADDELERİ VE KARARLAR").Bold();
        foreach (var d in p.Decisions)
            col.Item().PaddingTop(4).Column(c =>
            {
                c.Item().Text($"{d.Item.Order}. {d.Item.Title}").Bold();
                if (!string.IsNullOrWhiteSpace(d.Item.DecisionText)) c.Item().Text(d.Item.DecisionText);
                if (d.Item.VoteMode != VoteMode.None)
                {
                    var share = d.Result.YesSharePercent is { } pct ? $" · kabul eden arsa payı %{pct.ToString("0.##", Tr)}" : "";
                    c.Item().Text($"Oylama: {d.Result.Yes} kabul, {d.Result.No} ret, {d.Result.Abstain} çekimser — " +
                        (d.Result.Accepted ? "kabul edildi" : "kabul edilmedi") + share + ".").FontColor(Muted);
                }
                if (d.NoNames.Count > 0) c.Item().Text("Ret oyu verenler: " + string.Join(", ", d.NoNames)).FontSize(9).FontColor(Muted);
                if (d.AbstainNames.Count > 0) c.Item().Text("Çekimser kalanlar: " + string.Join(", ", d.AbstainNames)).FontSize(9).FontColor(Muted);
            });
        col.Item().PaddingTop(8).Text(MeetingTexts.MinutesClosing);
        col.Item().ShowEntire().Element(e => e.Column(c => SignatureBlock(c, "Toplantı Başkanı", "Yazman", "Yazman")));

        col.Item().PaddingTop(10).Text(a.Marked ? "TOPLANTIYA KATILAN KAT MALİKLERİ" : "KAT MALİKLERİ").Bold();
        col.Item().Table(table =>
        {
            table.ColumnsDefinition(c => { c.ConstantColumn(26); c.ConstantColumn(40); c.ConstantColumn(40); c.RelativeColumn(3); c.RelativeColumn(3); c.RelativeColumn(2); });
            table.Header(h => { foreach (var title in new[] { "Sıra", "Blok", "Daire", "Kat maliki", "Vekil", "İmza" }) h.Cell().Element(Head).AlignCenter().Text(title).FontSize(8).Bold(); });
            var n = 1;
            foreach (var r in p.Signers)
            {
                table.Cell().Element(Cell).AlignCenter().Text((n++).ToString(Tr));
                table.Cell().Element(Cell).AlignCenter().Text(r.Block);
                table.Cell().Element(Cell).AlignCenter().Text(r.UnitNumber);
                table.Cell().Element(Cell).Text(r.OwnerNames);
                table.Cell().Element(Cell).Text(r.ProxyName ?? "");
                table.Cell().Element(Cell).Text("");
            }
        });
    });
}
