using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Microsoft.Extensions.Logging;
using UglyToad.PdfPig;

namespace SiteManagement.Infrastructure.Payables;

/// <summary>
/// 16.12.2026: what could be read from a bill. Fields from an e-invoice XML or an e-Arşiv QR code are exact; fields found in text
/// (PDF text or OCR) by label rules are listed in <see cref="Uncertain"/> so the manager checks them. Nothing is guessed.
/// </summary>
public sealed record InvoiceDraft(
    string Source,
    string? PayeeName,
    IReadOnlyList<string> TaxNumbers,
    string? SubscriberNo,
    string? InvoiceNumber,
    DateOnly? InvoiceDate,
    DateOnly? DueDate,
    long? AmountMinorUnits,
    string? Ettn,
    IReadOnlySet<string> Uncertain)
{
    public static readonly InvoiceDraft Empty = new("none", null, [], null, null, null, null, null, null, new HashSet<string>());

    /// <summary>Exact fields win; the rest comes from <paramref name="other"/> and keeps its uncertainty.</summary>
    public InvoiceDraft Fill(InvoiceDraft other)
    {
        var uncertain = new HashSet<string>(Uncertain);
        T? Pick<T>(T? mine, T? theirs, string field)
        {
            if (mine is not null) return mine;
            if (theirs is not null && other.Uncertain.Contains(field)) uncertain.Add(field);
            return theirs;
        }
        return new InvoiceDraft(
            Source == "none" ? other.Source : other.Source == "none" ? Source : $"{Source}+{other.Source}",
            Pick(PayeeName, other.PayeeName, "payeeName"),
            TaxNumbers.Concat(other.TaxNumbers).Distinct().ToList(),
            Pick(SubscriberNo, other.SubscriberNo, "subscriberNo"),
            Pick(InvoiceNumber, other.InvoiceNumber, "invoiceNumber"),
            InvoiceDate ?? other.InvoiceDate,
            Pick(DueDate, other.DueDate, "dueDate"),
            Pick(AmountMinorUnits, other.AmountMinorUnits, "amount"),
            Ettn ?? other.Ettn,
            uncertain);
    }
}

/// <summary>Turkish bill text by labels that every bill shares ("Ödenecek Tutar", "Son Ödeme Tarihi"…); no per-company template.</summary>
public static class InvoiceText
{
    private static readonly string[] AmountLabels =
    [
        "ODENECEK TUTAR", "ODENECEK TOPLAM", "TOPLAM ODENECEK", "ODENECEK BORC", "ODENECEK MIKTAR", "FATURA TUTARI", "VERGILER DAHIL TOPLAM",
        "VERGILER DAHIL TOPLAM TUTAR", "GENEL TOPLAM", "FATURA TOPLAMI", "TOPLAM TUTAR", "ODENECEK"
    ];
    private static readonly string[] DueLabels = ["SON ODEME TARIHI", "SON ODEME TAR", "SON ODEME", "S.O.T", "SOT", "VADE TARIHI", "SON GUN"];
    private static readonly string[] IssueLabels = ["FATURA TARIHI", "DUZENLEME TARIHI", "DUZENLENME TARIHI", "BELGE TARIHI", "TARIH"];
    private static readonly string[] NumberLabels = ["FATURA NUMARASI", "FATURA NO", "FATURA SERI SIRA NO", "BELGE NO", "SERI NO"];
    private static readonly string[] SubscriberLabels =
        ["ABONE NO", "ABONE NUMARASI", "TESISAT NO", "TESISAT NUMARASI", "SOZLESME HESAP NO", "SOZLESME HESABI", "SOZLESME NO", "MUSTERI NO", "HESAP NUMARASI", "ABONE KODU"];
    private static readonly string[] TaxLabels = ["VERGI KIMLIK NO", "VERGI KIMLIK NUMARASI", "VERGI NO", "VKN", "V.K.N", "TCKN", "T.C. KIMLIK NO", "TC KIMLIK NO"];
    private static readonly string[] CompanyWords = ["A.S", "A S", "AS.", "LTD", "STI", "TIC", "SAN", "ELEKTRIK", "DAGITIM", "GAZ", "SU ", "ASANSOR", "HIZMET", "MUHASEBE", "TELEKOM", "TURKCELL", "VODAFONE"];

    private static readonly Regex Money = new(@"(?<![\d.,])(\d{1,3}(?:[.\s]\d{3})+|\d+)[,](\d{2})(?![\d])", RegexOptions.Compiled);
    private static readonly Regex DotMoney = new(@"(?<![\d.,])(\d+)\.(\d{2})(?![\d.,])", RegexOptions.Compiled);
    private static readonly Regex Date = new(@"(?<!\d)(\d{1,2})[./-](\d{1,2})[./-](\d{4})(?!\d)|(?<!\d)(\d{4})-(\d{2})-(\d{2})(?!\d)", RegexOptions.Compiled);
    private static readonly Regex EArsivNo = new(@"\b([A-Z0-9]{3}20\d{2}\d{9})\b", RegexOptions.Compiled);
    private static readonly Regex Uuid = new(@"\b([0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12})\b", RegexOptions.Compiled);

    public static InvoiceDraft Parse(string? text, string source)
    {
        if (string.IsNullOrWhiteSpace(text)) return InvoiceDraft.Empty with { Source = source };
        var lines = text.Replace("\r", "").Split('\n').Select(l => Regex.Replace(l, @"[ \t]+", " ").Trim()).Where(l => l.Length > 0).ToList();
        var folded = lines.Select(Fold).ToList();
        var uncertain = new HashSet<string>();

        long? amount = null;
        foreach (var label in AmountLabels)
        {
            amount = AfterLabel(lines, folded, label, ParseMoney);
            if (amount is > 0) break;
        }

        var due = First(DueLabels, l => AfterLabel(lines, folded, l, ParseDate));
        var issue = First(IssueLabels, l => AfterLabel(lines, folded, l, ParseDate));
        var number = First(NumberLabels, l => AfterLabel(lines, folded, l, ParseCode));
        var joined = string.Join("\n", lines);
        number ??= EArsivNo.Match(joined.ToUpperInvariant()) is { Success: true } m ? m.Groups[1].Value : null;
        var subscriber = First(SubscriberLabels, l => AfterLabel(lines, folded, l, ParseCode));
        var taxes = TaxNumbersOf(lines, folded);
        var ettn = Uuid.Match(joined) is { Success: true } u ? u.Groups[1].Value.ToLowerInvariant() : null;
        var payee = PayeeOf(lines, folded);

        // Text is read by rules: every value found this way is checked by the manager.
        if (amount is not null) uncertain.Add("amount");
        if (due is not null) uncertain.Add("dueDate");
        if (number is not null) uncertain.Add("invoiceNumber");
        if (subscriber is not null) uncertain.Add("subscriberNo");
        if (payee is not null) uncertain.Add("payeeName");
        return new InvoiceDraft(source, payee, taxes, subscriber, number, issue, due, amount, ettn, uncertain);
    }

    private static T? First<T>(IEnumerable<string> labels, Func<string, T?> read) where T : struct
    {
        foreach (var l in labels) if (read(l) is { } v) return v;
        return null;
    }

    private static string? First(IEnumerable<string> labels, Func<string, string?> read)
    {
        foreach (var l in labels) if (read(l) is { Length: > 0 } v) return v;
        return null;
    }

    /// <summary>The value on the label's line after the label, else on the next two lines.</summary>
    private static T? AfterLabel<T>(IReadOnlyList<string> lines, IReadOnlyList<string> folded, string label, Func<string, T?> parse)
    {
        for (var i = 0; i < folded.Count; i++)
        {
            var at = IndexOfWord(folded[i], label);
            if (at < 0) continue;
            var rest = lines[i].Length >= at + label.Length ? lines[i][(at + label.Length)..] : "";
            if (parse(rest.TrimStart(' ', ':', '.', '-', '\t')) is { } here) return here;
            for (var j = i + 1; j <= i + 2 && j < lines.Count; j++)
                if (parse(lines[j]) is { } next) return next;
        }
        return default;
    }

    /// <summary>A label at a word start ("TARIH" must not match inside "FATURA TARIHI" twice).</summary>
    private static int IndexOfWord(string folded, string label)
    {
        var at = folded.IndexOf(label, StringComparison.Ordinal);
        while (at >= 0)
        {
            if (at == 0 || !char.IsLetterOrDigit(folded[at - 1])) return at;
            at = folded.IndexOf(label, at + 1, StringComparison.Ordinal);
        }
        return -1;
    }

    public static long? ParseMoney(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        if (Money.Match(text) is { Success: true } m)
            return long.Parse(Regex.Replace(m.Groups[1].Value, @"[.\s]", ""), CultureInfo.InvariantCulture) * 100 + long.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture);
        if (DotMoney.Match(text) is { Success: true } d)
            return long.Parse(d.Groups[1].Value, CultureInfo.InvariantCulture) * 100 + long.Parse(d.Groups[2].Value, CultureInfo.InvariantCulture);
        return null;
    }

    public static DateOnly? ParseDate(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        foreach (Match m in Date.Matches(text))
        {
            int y, mo, d;
            if (m.Groups[3].Success) { d = int.Parse(m.Groups[1].Value); mo = int.Parse(m.Groups[2].Value); y = int.Parse(m.Groups[3].Value); }
            else { y = int.Parse(m.Groups[4].Value); mo = int.Parse(m.Groups[5].Value); d = int.Parse(m.Groups[6].Value); }
            if (y is >= 2000 and <= 2100 && mo is >= 1 and <= 12 && d >= 1 && d <= DateTime.DaysInMonth(y, mo)) return new DateOnly(y, mo, d);
        }
        return null;
    }

    private static string? ParseCode(string text)
    {
        var m = Regex.Match(text ?? "", @"^[:#\s]*([A-Z0-9][A-Z0-9\-/]{3,39})", RegexOptions.IgnoreCase);
        if (!m.Success) return null;
        var code = m.Groups[1].Value.TrimEnd('-', '/');
        return code.Any(char.IsDigit) ? code.ToUpperInvariant() : null;
    }

    private static List<string> TaxNumbersOf(IReadOnlyList<string> lines, IReadOnlyList<string> folded)
    {
        var found = new List<string>();
        for (var i = 0; i < folded.Count; i++)
            foreach (var label in TaxLabels)
            {
                var at = IndexOfWord(folded[i], label);
                if (at < 0) continue;
                var tail = lines[i][Math.Min(lines[i].Length, at + label.Length)..] + " " + (i + 1 < lines.Count ? lines[i + 1] : "");
                if (Regex.Match(tail, @"(?<!\d)(\d{10,11})(?!\d)") is { Success: true } m && !found.Contains(m.Groups[1].Value)) found.Add(m.Groups[1].Value);
                break;
            }
        return found;
    }

    /// <summary>The seller is usually a company line near the top, before "SAYIN" (the buyer).</summary>
    private static string? PayeeOf(IReadOnlyList<string> lines, IReadOnlyList<string> folded)
    {
        var limit = Math.Min(lines.Count, 15);
        var sayin = folded.Take(limit).ToList().FindIndex(l => l.StartsWith("SAYIN", StringComparison.Ordinal));
        if (sayin >= 0) limit = sayin;
        for (var i = 0; i < limit; i++)
        {
            var f = folded[i];
            if (f.Length < 4 || f.Any(char.IsDigit) && f.Count(char.IsDigit) > 4) continue;
            if (f.StartsWith("E-ARSIV", StringComparison.Ordinal) || f.StartsWith("E-FATURA", StringComparison.Ordinal) || f is "FATURA" or "E-ARSIV FATURA") continue;
            if (CompanyWords.Any(w => f.Contains(w, StringComparison.Ordinal))) return Clean(lines[i]);
        }
        return null;
    }

    private static string Clean(string value)
    {
        var text = value.Trim().Trim(':', '-', ',');
        return text.Length <= 120 ? text : text[..120];
    }

    /// <summary>Upper case, Turkish letters to ASCII, so labels match whatever the font or OCR did.</summary>
    public static string Fold(string value)
    {
        var sb = new StringBuilder(value.Length);
        foreach (var ch in value.ToUpper(new CultureInfo("tr-TR")))
            sb.Append(ch switch { 'İ' => 'I', 'I' => 'I', 'Ş' => 'S', 'Ğ' => 'G', 'Ü' => 'U', 'Ö' => 'O', 'Ç' => 'C', 'Â' => 'A', 'Î' => 'I', 'Û' => 'U', _ => ch });
        return sb.ToString();
    }
}

/// <summary>The JSON in an e-Arşiv invoice's QR code (GİB): exact values.</summary>
public static class EArsivQr
{
    public static InvoiceDraft? TryParse(string? payload)
    {
        if (string.IsNullOrWhiteSpace(payload)) return null;
        var start = payload.IndexOf('{');
        var end = payload.LastIndexOf('}');
        if (start < 0 || end <= start) return null;
        try
        {
            using var doc = JsonDocument.Parse(payload[start..(end + 1)]);
            var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var p in doc.RootElement.EnumerateObject())
                map[p.Name.Trim()] = p.Value.ValueKind == JsonValueKind.String ? p.Value.GetString() ?? "" : p.Value.GetRawText();
            string? Get(params string[] keys) => keys.Select(k => map.GetValueOrDefault(k)).FirstOrDefault(v => !string.IsNullOrWhiteSpace(v));
            var seller = Get("vkntckn", "vkn", "tckn");
            var number = Get("no", "faturano");
            var amount = ParseAmount(Get("odenecek", "odenecektutar", "vergidahil", "genelToplam"));
            if (seller is null && number is null && amount is null) return null;
            return new InvoiceDraft("qr", null, seller is null ? [] : [seller], null, number?.ToUpperInvariant(),
                InvoiceText.ParseDate(Get("tarih") ?? ""), null, amount, Get("ettn")?.ToLowerInvariant(), new HashSet<string>());
        }
        catch (JsonException) { return null; }
    }

    /// <summary>"3600", "3600.00", "3.600,00" or "3600,5".</summary>
    public static long? ParseAmount(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var v = value.Trim().Replace(" ", "").Replace("TL", "", StringComparison.OrdinalIgnoreCase).Replace("TRY", "", StringComparison.OrdinalIgnoreCase);
        if (v.Contains(',')) v = v.Replace(".", "").Replace(',', '.');
        return decimal.TryParse(v, NumberStyles.Number, CultureInfo.InvariantCulture, out var d) && d > 0 ? (long)Math.Round(d * 100, MidpointRounding.AwayFromZero) : null;
    }
}

/// <summary>A UBL-TR e-invoice (e-Fatura / e-Arşiv XML): exact values, read by element names whatever the namespace prefixes.</summary>
public static class UblInvoice
{
    public static InvoiceDraft? TryParse(byte[] content)
    {
        try
        {
            using var stream = new MemoryStream(content);
            var doc = XDocument.Load(stream, LoadOptions.None);
            var root = doc.Root;
            if (root is null || root.Name.LocalName is not ("Invoice" or "CreditNote")) return null;
            static XElement? Child(XElement? e, string name) => e?.Elements().FirstOrDefault(x => x.Name.LocalName == name);
            static XElement? Path(XElement? e, params string[] names) { foreach (var n in names) e = Child(e, n); return e; }

            var party = Path(root, "AccountingSupplierParty", "Party");
            var name = Path(party, "PartyName", "Name")?.Value ?? Path(party, "PartyLegalEntity", "RegistrationName")?.Value;
            if (string.IsNullOrWhiteSpace(name) && Child(party, "Person") is { } person)
                name = $"{Child(person, "FirstName")?.Value} {Child(person, "FamilyName")?.Value}".Trim();
            var taxes = party?.Elements().Where(x => x.Name.LocalName == "PartyIdentification")
                .Select(x => Child(x, "ID")).Where(x => x is not null && (string?)x.Attribute("schemeID") is "VKN" or "TCKN")
                .Select(x => x!.Value.Trim()).Where(v => v.Length is 10 or 11).ToList() ?? [];
            var due = Path(root, "PaymentMeans", "PaymentDueDate")?.Value ?? Path(root, "PaymentTerms", "PaymentDueDate")?.Value;
            var amount = Path(root, "LegalMonetaryTotal", "PayableAmount")?.Value;
            return new InvoiceDraft("xml", string.IsNullOrWhiteSpace(name) ? null : name.Trim(), taxes, null, Child(root, "ID")?.Value.Trim().ToUpperInvariant(),
                InvoiceText.ParseDate(Child(root, "IssueDate")?.Value ?? ""), InvoiceText.ParseDate(due ?? ""), EArsivQr.ParseAmount(amount),
                Child(root, "UUID")?.Value.Trim().ToLowerInvariant(), new HashSet<string>());
        }
        catch (Exception ex) when (ex is System.Xml.XmlException or InvalidOperationException) { return null; }
    }
}

/// <summary>
/// Local open-source tools in the service image (no AI, nothing leaves the server): poppler's pdftoppm renders PDF pages, zbarimg reads
/// QR codes, tesseract reads text (tur+eng). A missing tool skips its step.
/// </summary>
public interface IInvoiceTools
{
    Task<string?> ReadQrAsync(string imagePath, CancellationToken ct);
    Task<string?> OcrAsync(string imagePath, CancellationToken ct);
    Task<IReadOnlyList<string>> RenderPdfAsync(string pdfPath, string outputPrefix, int pages, CancellationToken ct);
}

public sealed class CliInvoiceTools(ILogger<CliInvoiceTools> logger) : IInvoiceTools
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(40);

    public async Task<string?> ReadQrAsync(string imagePath, CancellationToken ct)
    {
        var (ok, output) = await RunAsync("zbarimg", ["--quiet", "--raw", "-Sdisable", "-Sqrcode.enable", imagePath], ct);
        return ok && !string.IsNullOrWhiteSpace(output) ? output.Trim() : null;
    }

    public async Task<string?> OcrAsync(string imagePath, CancellationToken ct)
    {
        var (ok, output) = await RunAsync("tesseract", [imagePath, "stdout", "-l", "tur+eng", "--psm", "3"], ct);
        return ok && !string.IsNullOrWhiteSpace(output) ? output : null;
    }

    public async Task<IReadOnlyList<string>> RenderPdfAsync(string pdfPath, string outputPrefix, int pages, CancellationToken ct)
    {
        var (ok, _) = await RunAsync("pdftoppm", ["-r", "200", "-f", "1", "-l", pages.ToString(CultureInfo.InvariantCulture), "-png", pdfPath, outputPrefix], ct);
        if (!ok) return [];
        var dir = System.IO.Path.GetDirectoryName(outputPrefix)!;
        var name = System.IO.Path.GetFileName(outputPrefix);
        return Directory.GetFiles(dir, name + "-*.png").Order(StringComparer.Ordinal).ToList();
    }

    private async Task<(bool Ok, string Output)> RunAsync(string tool, IReadOnlyList<string> args, CancellationToken ct)
    {
        var info = new ProcessStartInfo(tool) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true };
        foreach (var a in args) info.ArgumentList.Add(a);
        info.Environment["OMP_THREAD_LIMIT"] = "1";
        try
        {
            using var process = Process.Start(info);
            if (process is null) return (false, "");
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(Timeout);
            var stdout = process.StandardOutput.ReadToEndAsync(timeout.Token);
            var stderr = process.StandardError.ReadToEndAsync(timeout.Token);
            try { await process.WaitForExitAsync(timeout.Token); }
            catch (OperationCanceledException) { try { process.Kill(true); } catch { /* already gone */ } logger.LogWarning("{Tool} timed out", tool); return (false, ""); }
            await stderr;
            return (process.ExitCode == 0, await stdout);
        }
        catch (System.ComponentModel.Win32Exception)
        {
            // Not installed here (a developer machine): this step is skipped.
            logger.LogInformation("{Tool} is not installed; skipped.", tool);
            return (false, "");
        }
    }
}

/// <summary>Reads a bill: XML exactly; a PDF by its text and QR code; an image by its QR code and OCR.</summary>
public sealed class InvoiceReader(IInvoiceTools tools, ILogger<InvoiceReader> logger)
{
    public async Task<InvoiceDraft> ReadAsync(byte[] content, string contentType, CancellationToken ct)
    {
        if (contentType == "application/xml") return UblInvoice.TryParse(content) ?? InvoiceDraft.Empty with { Source = "xml" };

        var work = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "site-invoice-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(work);
        try
        {
            if (contentType == "application/pdf")
            {
                var pdf = System.IO.Path.Combine(work, "in.pdf");
                await File.WriteAllBytesAsync(pdf, content, ct);
                var text = PdfText(content);
                var images = await tools.RenderPdfAsync(pdf, System.IO.Path.Combine(work, "page"), 2, ct);
                var qr = await FirstQrAsync(images, ct);
                var hasText = text.Count(char.IsLetterOrDigit) >= 40;
                // A scanned PDF has no text layer: its first page is read by OCR.
                var read = hasText ? InvoiceText.Parse(text, "pdf") : images.Count > 0 ? InvoiceText.Parse(await tools.OcrAsync(images[0], ct), "ocr") : InvoiceDraft.Empty;
                return qr is null ? read : qr.Fill(read);
            }

            var image = System.IO.Path.Combine(work, contentType == "image/png" ? "in.png" : "in.jpg");
            await File.WriteAllBytesAsync(image, content, ct);
            var code = EArsivQr.TryParse(await tools.ReadQrAsync(image, ct));
            var ocr = InvoiceText.Parse(await tools.OcrAsync(image, ct), "ocr");
            return code is null ? ocr : code.Fill(ocr);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "A bill could not be read.");
            return InvoiceDraft.Empty;
        }
        finally
        {
            try { Directory.Delete(work, true); } catch { /* temp */ }
        }
    }

    private async Task<InvoiceDraft?> FirstQrAsync(IReadOnlyList<string> images, CancellationToken ct)
    {
        foreach (var image in images)
            if (EArsivQr.TryParse(await tools.ReadQrAsync(image, ct)) is { } qr) return qr;
        return null;
    }

    private static string PdfText(byte[] content)
    {
        try
        {
            using var pdf = PdfDocument.Open(content);
            var sb = new StringBuilder();
            foreach (var page in pdf.GetPages().Take(3))
            {
                // Lines by position: words on the same baseline belong together.
                foreach (var line in page.GetWords().GroupBy(w => Math.Round(w.BoundingBox.Bottom / 3)).OrderByDescending(g => g.Key))
                    sb.AppendLine(string.Join(' ', line.OrderBy(w => w.BoundingBox.Left).Select(w => w.Text)));
            }
            return sb.ToString();
        }
        catch (Exception) { return ""; }
    }
}
