using System.Globalization;
using System.Security.Claims;
using System.Text;
using CourseManagement.Domain;
using CourseManagement.Infrastructure;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace CourseManagement.API;

public sealed record PdfSummaryItem(string? Label, string? Value);
public sealed record PdfDocumentSection(string? Heading, IReadOnlyList<PdfSummaryItem>? Summary, IReadOnlyList<string?>? Headers,
    IReadOnlyList<IReadOnlyList<string?>>? Rows);
public sealed record PdfDocumentRequest(string? Title, string? Scope, string? FileName, IReadOnlyList<PdfDocumentSection>? Sections);

/// <summary>
/// Reports and statements as real PDF files (15.12.2026, decision of the product owner). The panel already builds the
/// report tables for Excel; it sends the same table here and the server lays it out with QuestPDF, so the Excel file and
/// the PDF always hold the same rows and every device gets the same document. The institution name and the date are
/// written by the server. Nothing is stored; the request is only rendered for a member of the workspace.
/// </summary>
public static class PdfDocumentEndpoints
{
    public const int MaxSections = 12;
    public const int MaxColumns = 16;
    public const int MaxRows = 5000;
    public const int MaxCellLength = 500;
    private const long MaxRequestBytes = 4_000_000;
    private static readonly TimeZoneInfo Istanbul = TimeZoneInfo.FindSystemTimeZoneById("Europe/Istanbul");
    private static readonly CultureInfo Turkish = CultureInfo.GetCultureInfo("tr-TR");

    static PdfDocumentEndpoints() => QuestPDF.Settings.License = LicenseType.Community;

    public static void MapPdfDocumentEndpoints(this RouteGroupBuilder api)
    {
        api.MapPost("/workspaces/{workspaceId:guid}/documents/pdf", async (Guid workspaceId, PdfDocumentRequest request,
            ClaimsPrincipal user, CourseManagementDbContext db, CancellationToken ct) =>
        {
            var userId = Guid.Parse(user.FindFirstValue("sub")!);
            var workspace = await db.Workspaces.AsNoTracking().SingleOrDefaultAsync(item => item.Id == workspaceId, ct);
            if (workspace is null) return Results.NotFound();
            var isMember = workspace.OwnerUserId == userId || await db.Memberships.AnyAsync(member => member.WorkspaceId == workspaceId
                && member.UserId == userId && member.IsActive && member.Role == WorkspaceRole.Teacher, ct);
            if (!isMember) return Results.NotFound();

            var error = Validate(request);
            if (error is not null) return Results.BadRequest(new { code = error });

            var now = TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, Istanbul);
            var bytes = Render(workspace.Name, request, now);
            return Results.File(bytes, "application/pdf", SafeFileName(request.FileName, request.Title!, now));
        })
        .WithMetadata(new ReadOnlyWorkspaceOperationMetadata())
        .WithMetadata(new RequestSizeLimitAttribute(MaxRequestBytes));
    }

    public static string? Validate(PdfDocumentRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.Title) || request.Title.Trim().Length > 200 || request.Scope?.Length > 1000)
            return "Pdf.InvalidDocument";
        var sections = request.Sections;
        if (sections is null || sections.Count is 0 or > MaxSections) return "Pdf.InvalidDocument";
        var rows = 0;
        foreach (var section in sections)
        {
            if (section is null || section.Heading?.Length > 200 || section.Summary?.Count > 20) return "Pdf.InvalidDocument";
            var columns = section.Headers?.Count ?? 0;
            if (columns > MaxColumns) return "Pdf.TooManyColumns";
            if (section.Rows is { Count: > 0 } && columns == 0) return "Pdf.InvalidDocument";
            rows += section.Rows?.Count ?? 0;
            if (section.Rows?.Any(row => row is null || row.Count > columns) == true) return "Pdf.InvalidDocument";
        }
        return rows > MaxRows ? "Pdf.TooManyRows" : null;
    }

    public static byte[] Render(string workspaceName, PdfDocumentRequest request, DateTimeOffset now)
    {
        var widest = request.Sections!.Max(section => section.Headers?.Count ?? 0);
        var landscape = widest > 6;
        var fontSize = widest > 10 ? 7.5f : widest > 6 ? 8.5f : 9.5f;

        return Document.Create(container => container.Page(page =>
        {
            page.Size(landscape ? PageSizes.A4.Landscape() : PageSizes.A4);
            page.Margin(28);
            page.DefaultTextStyle(style => style.FontSize(fontSize).FontColor("#18212F"));

            page.Header().PaddingBottom(10).Column(column =>
            {
                column.Spacing(2);
                column.Item().Text(Clip(request.Title!, 200)).FontSize(16).Bold();
                column.Item().Text(text =>
                {
                    text.Span("Kurum: ").SemiBold();
                    text.Span(workspaceName);
                    text.Span("     Oluşturma: ").SemiBold();
                    text.Span(now.ToString("dd.MM.yyyy HH:mm", Turkish));
                });
                if (!string.IsNullOrWhiteSpace(request.Scope))
                    column.Item().Text(Clip(request.Scope, 1000)).FontColor("#4A5565");
                column.Item().PaddingTop(4).LineHorizontal(1).LineColor("#CBD2DC");
            });

            page.Content().Column(column =>
            {
                column.Spacing(14);
                foreach (var section in request.Sections!)
                    column.Item().Element(item => Section(item, section));
            });

            page.Footer().AlignRight().Text(text =>
            {
                text.DefaultTextStyle(style => style.FontSize(8).FontColor("#6B7280"));
                text.Span("maxkampüs · Sayfa ");
                text.CurrentPageNumber();
                text.Span(" / ");
                text.TotalPages();
            });
        })).GeneratePdf();
    }

    private static void Section(IContainer container, PdfDocumentSection section) => container.Column(column =>
    {
        column.Spacing(6);
        if (!string.IsNullOrWhiteSpace(section.Heading))
            column.Item().Text(Clip(section.Heading, 200)).FontSize(12).SemiBold();
        if (section.Summary is { Count: > 0 })
            column.Item().Table(table =>
            {
                table.ColumnsDefinition(columns => { columns.ConstantColumn(170); columns.RelativeColumn(); });
                foreach (var item in section.Summary)
                {
                    table.Cell().PaddingVertical(2).Text(Clip(item.Label ?? string.Empty, 200)).SemiBold();
                    table.Cell().PaddingVertical(2).Text(Clip(item.Value ?? string.Empty, MaxCellLength));
                }
            });

        var headers = section.Headers ?? [];
        if (headers.Count == 0) return;
        var rows = section.Rows ?? [];
        column.Item().Table(table =>
        {
            table.ColumnsDefinition(columns => { foreach (var _ in headers) columns.RelativeColumn(); });
            table.Header(header =>
            {
                foreach (var title in headers)
                    header.Cell().Background("#EEF2F7").Border(0.5f).BorderColor("#CBD2DC").Padding(4)
                        .Text(Clip(title ?? string.Empty, 200)).SemiBold();
            });
            if (rows.Count == 0)
            {
                table.Cell().ColumnSpan((uint)headers.Count).Border(0.5f).BorderColor("#CBD2DC").Padding(4)
                    .Text("Kayıt yok").FontColor("#6B7280");
                return;
            }
            for (var index = 0; index < rows.Count; index++)
            {
                var row = rows[index];
                var background = index % 2 == 1 ? "#F8FAFC" : "#FFFFFF";
                for (var cell = 0; cell < headers.Count; cell++)
                    table.Cell().Background(background).Border(0.5f).BorderColor("#CBD2DC").Padding(4)
                        .Text(Clip(cell < row.Count ? row[cell] ?? string.Empty : string.Empty, MaxCellLength));
            }
        });
    });

    private static string Clip(string value, int max) => value.Length <= max ? value : value[..(max - 1)] + "…";

    /// <summary>An ASCII file name such as "ogrenci-listesi-2026-12-15.pdf" (Turkish letters folded).</summary>
    public static string SafeFileName(string? requested, string title, DateTimeOffset now)
    {
        var source = string.IsNullOrWhiteSpace(requested) ? $"{title}-{now:yyyy-MM-dd}" : requested;
        if (source.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase)) source = source[..^4];
        var folded = new StringBuilder();
        foreach (var letter in source.ToLower(Turkish))
        {
            var mapped = letter switch { 'ç' => 'c', 'ğ' => 'g', 'ı' => 'i', 'ö' => 'o', 'ş' => 's', 'ü' => 'u', _ => letter };
            folded.Append(mapped is >= 'a' and <= 'z' or >= '0' and <= '9' ? mapped : '-');
        }
        var name = string.Join('-', folded.ToString().Split('-', StringSplitOptions.RemoveEmptyEntries));
        if (name.Length > 80) name = name[..80].TrimEnd('-');
        return (name.Length == 0 ? "belge" : name) + ".pdf";
    }
}
