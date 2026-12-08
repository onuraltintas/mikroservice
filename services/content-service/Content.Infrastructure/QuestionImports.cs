using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using Content.Application;
using Content.Domain;
using Content.Domain.Bodies;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;
using EduPlatform.Shared.Kernel.Exceptions;

namespace Content.Infrastructure;

/// <summary>
/// ADR-002 F1 (09.12.2026): "Excel içe aktarma". The first sheet's first row holds the column names below (any order);
/// each further row is a question. Text is plain (paragraphs on new lines); formulas, images and other answer types are
/// added in the editor. Rows are checked with the same body rules as the editor before anything is created.
/// </summary>
public sealed class QuestionImports(IContentItems items, ICurriculumDirectory curriculum) : IQuestionImports
{
    public const int MaxRows = 300;
    public const long MaxBytes = 5 * 1024 * 1024;

    public static readonly string[] Columns =
        ["Başlık", "Tür", "Soru", "A", "B", "C", "D", "E", "Doğru yanıt", "Çözüm", "Kazanım kodu", "Zorluk", "Bilişsel düzey", "Amaç"];

    private static readonly Dictionary<string, string> Types = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Çoktan seçmeli"] = "single", ["Tek seçimli"] = "single", ["Çoklu seçim"] = "multiple", ["Doğru-Yanlış"] = "trueFalse",
        ["Doğru/Yanlış"] = "trueFalse", ["Kısa yanıt"] = "shortText"
    };

    private static readonly Dictionary<string, BloomLevel> Blooms = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Hatırlama"] = BloomLevel.Remember, ["Anlama"] = BloomLevel.Understand, ["Uygulama"] = BloomLevel.Apply,
        ["Analiz"] = BloomLevel.Analyze, ["Değerlendirme"] = BloomLevel.Evaluate, ["Yaratma"] = BloomLevel.Create
    };

    private static readonly Dictionary<string, QuestionPurpose> Purposes = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Hazır bulunuşluk"] = QuestionPurpose.Readiness, ["Alıştırma"] = QuestionPurpose.Practice, ["İzleme"] = QuestionPurpose.Monitoring,
        ["Değerlendirme"] = QuestionPurpose.Assessment, ["Deneme"] = QuestionPurpose.MockExam
    };

    private sealed record Planned(QuestionImportRow Preview, CreateContentItemRequest? Request);

    public async Task<QuestionImportPreview> PreviewAsync(QuestionImportPlacement placement, Stream workbook, CancellationToken ct) =>
        (await PlanAsync(placement, workbook, ct)).Preview;

    public async Task<QuestionImportResult> ImportAsync(QuestionImportPlacement placement, Stream workbook, string fingerprint, Guid by,
        CancellationToken ct)
    {
        var plan = await PlanAsync(placement, workbook, ct);
        if (plan.Preview.Fingerprint != fingerprint)
            throw new BusinessRuleException("Content.ImportStale", "Dosya ya da seçilen yer önizlemeden sonra değişti; yeniden önizleyin.");
        if (!plan.Preview.CanImport) throw new BusinessRuleException("Content.ImportInvalid", "Sorunlu satırları düzeltip yeniden yükleyin.");
        var ids = new List<Guid>();
        foreach (var row in plan.Rows)
            ids.Add((await items.CreateAsync(row.Request!, by, ct)).Id);
        return new QuestionImportResult(ids.Count, ids);
    }

    private sealed record Plan(QuestionImportPreview Preview, IReadOnlyList<Planned> Rows);

    private async Task<Plan> PlanAsync(QuestionImportPlacement placement, Stream workbook, CancellationToken ct)
    {
        using var copy = new MemoryStream();
        await workbook.CopyToAsync(copy, ct);
        if (copy.Length is 0 or > MaxBytes) throw new BusinessRuleException("Content.ImportFile", "Dosya boş ya da 5 MB'den büyük.");
        var hash = Convert.ToHexString(SHA256.HashData(copy.ToArray())).ToLowerInvariant();
        copy.Position = 0;
        var table = Read(copy);
        if (table.Count == 0) throw new BusinessRuleException("Content.ImportFile", "İlk sayfada başlık satırı yok.");
        var header = table[0];
        var index = Columns.ToDictionary(c => c, c => header.FindIndex(h => string.Equals(h.Trim(), c, StringComparison.OrdinalIgnoreCase)));
        var missing = new[] { "Başlık", "Tür", "Soru", "Doğru yanıt" }.Where(c => index[c] < 0).ToArray();
        if (missing.Length > 0) throw new BusinessRuleException("Content.ImportColumns", $"Eksik sütun: {string.Join(", ", missing)}. Örnek dosyayı kullanın.");
        var rows = table.Skip(1).Select((cells, i) => (Number: i + 2, Cells: cells)).Where(r => r.Cells.Any(c => c.Trim().Length > 0)).ToList();
        if (rows.Count is 0 or > MaxRows) throw new BusinessRuleException("Content.ImportRows", $"Dosyada 1–{MaxRows} soru olmalıdır.");

        var outcomes = rows.Any(r => At(r.Cells, index["Kazanım kodu"]).Length > 0)
            ? await curriculum.OutcomeCodesAsync(placement.LessonId, ct) : new Dictionary<string, Guid>();
        var exams = (placement.ExamCodes ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var planned = new List<Planned>();
        foreach (var (number, cells) in rows)
        {
            var issues = new List<string>();
            string Get(string column) => At(cells, index[column]);
            var title = Get("Başlık");
            if (title.Length is 0 or > 200) issues.Add("Başlık 1–200 karakter olmalı.");
            var type = Types.GetValueOrDefault(Get("Tür"));
            if (type is null) issues.Add($"Tür şunlardan biri olmalı: {string.Join(", ", Types.Keys.Distinct())}.");
            var choices = new[] { "A", "B", "C", "D", "E" }.Select(l => (Id: l, Text: Get(l))).Where(x => x.Text.Length > 0).ToArray();
            var answer = Get("Doğru yanıt");
            var interaction = type switch
            {
                "single" => Single(choices, answer, issues),
                "multiple" => Multiple(choices, answer, issues),
                "trueFalse" => TrueFalse(answer, issues),
                "shortText" => ShortText(answer, issues),
                _ => null
            };
            var outcomeCode = Get("Kazanım kodu");
            Guid? outcome = null;
            if (outcomeCode.Length > 0)
            {
                if (outcomes.TryGetValue(outcomeCode, out var found)) outcome = found;
                else issues.Add($"\"{outcomeCode}\" kazanımı bu derste yok.");
            }
            int? difficulty = null;
            if (Get("Zorluk") is { Length: > 0 } d)
                if (int.TryParse(d, out var value) && value is >= 1 and <= 5) difficulty = value; else issues.Add("Zorluk 1–5 olmalı.");
            BloomLevel? bloom = null;
            if (Get("Bilişsel düzey") is { Length: > 0 } b)
                if (Blooms.TryGetValue(b, out var level)) bloom = level; else issues.Add($"Bilişsel düzey şunlardan biri olmalı: {string.Join(", ", Blooms.Keys)}.");
            QuestionPurpose? purpose = null;
            if (Get("Amaç") is { Length: > 0 } p)
                if (Purposes.TryGetValue(p, out var value)) purpose = value; else issues.Add($"Amaç şunlardan biri olmalı: {string.Join(", ", Purposes.Keys)}.");

            CreateContentItemRequest? request = null;
            if (interaction is not null && issues.Count == 0)
            {
                var body = new JsonObject
                {
                    ["stem"] = Doc(Get("Soru")),
                    ["parts"] = new JsonArray(new JsonObject { ["id"] = "a", ["points"] = 1, ["interaction"] = interaction })
                };
                if (Get("Çözüm") is { Length: > 0 } solution) body["solution"] = Doc(solution);
                var structure = QuestionBody.Check(body).Items.Where(x => x.Level == BodyIssueLevel.Structure).Select(x => x.Message);
                issues.AddRange(structure);
                var classification = ContentClassification.Empty with
                {
                    ExamCodes = exams, Grade = placement.Grade, LessonId = placement.LessonId, UnitId = placement.UnitId, TopicId = placement.TopicId,
                    Outcomes = outcome is { } o ? [new OutcomeLink(o, OutcomeRole.Primary)] : [], Difficulty = difficulty, Bloom = bloom, Purpose = purpose
                };
                try { classification = classification.Normalize(); }
                catch (BusinessRuleException e) { issues.Add(e.Message); }
                if (issues.Count == 0)
                    request = new CreateContentItemRequest(placement.LibraryId, ContentType.Question, title, QuestionBody.SchemaVersion,
                        JsonSerializer.SerializeToElement(body), classification);
            }
            planned.Add(new Planned(new QuestionImportRow(number, title, type ?? Get("Tür"), choices.Length, outcomeCode.Length > 0 ? outcomeCode : null, issues), request));
        }

        var fingerprint = Convert.ToHexString(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(hash + "|" + JsonSerializer.Serialize(placement))))
            .ToLowerInvariant();
        var ready = planned.Count(x => x.Request is not null);
        return new Plan(new QuestionImportPreview(fingerprint, planned.Count, ready, planned.Select(x => x.Preview).ToArray(), ready == planned.Count), planned);
    }

    private static JsonObject? Single((string Id, string Text)[] choices, string answer, List<string> issues)
    {
        if (choices.Length < 2) { issues.Add("En az iki şık (A, B) yazılmalı."); return null; }
        var correct = answer.Trim().ToUpperInvariant();
        if (!choices.Any(c => c.Id == correct)) { issues.Add("Doğru yanıt yazılı şıklardan biri olmalı (A–E)."); return null; }
        return new JsonObject { ["type"] = "single", ["correct"] = correct, ["choices"] = Choices(choices) };
    }

    private static JsonObject? Multiple((string Id, string Text)[] choices, string answer, List<string> issues)
    {
        if (choices.Length < 2) { issues.Add("En az iki şık (A, B) yazılmalı."); return null; }
        var correct = answer.Split([',', ';', ' '], StringSplitOptions.RemoveEmptyEntries).Select(x => x.Trim().ToUpperInvariant()).Distinct().ToArray();
        if (correct.Length == 0 || correct.Any(x => choices.All(c => c.Id != x))) { issues.Add("Doğru yanıtlar yazılı şıklardan olmalı (ör. A,C)."); return null; }
        return new JsonObject
        {
            ["type"] = "multiple", ["correct"] = new JsonArray(correct.Select(x => (JsonNode)x).ToArray()), ["scoring"] = "allOrNothing", ["choices"] = Choices(choices)
        };
    }

    private static JsonObject? TrueFalse(string answer, List<string> issues) => answer.Trim().ToLower(new System.Globalization.CultureInfo("tr-TR")) switch
    {
        "doğru" or "d" => new JsonObject { ["type"] = "trueFalse", ["correct"] = true },
        "yanlış" or "y" => new JsonObject { ["type"] = "trueFalse", ["correct"] = false },
        _ => Fail(issues, "Doğru yanıt \"Doğru\" ya da \"Yanlış\" olmalı.")
    };

    private static JsonObject? ShortText(string answer, List<string> issues)
    {
        var accepted = answer.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (accepted.Length == 0) return Fail(issues, "Kabul edilen yanıtları noktalı virgülle yazın.");
        return new JsonObject { ["type"] = "shortText", ["accepted"] = new JsonArray(accepted.Select(x => (JsonNode)x).ToArray()), ["ignoreTurkishLetters"] = false };
    }

    private static JsonObject? Fail(List<string> issues, string message) { issues.Add(message); return null; }

    private static JsonArray Choices((string Id, string Text)[] choices) =>
        new(choices.Select(c => (JsonNode)new JsonObject { ["id"] = c.Id, ["content"] = Doc(c.Text) }).ToArray());

    /// <summary>Plain text as a rich-text document: one paragraph per line.</summary>
    private static JsonObject Doc(string text) => new()
    {
        ["type"] = "doc",
        ["content"] = new JsonArray(text.Replace("\r\n", "\n").Split('\n').Select(line => line.Trim()).Where(line => line.Length > 0)
            .Select(line => (JsonNode)new JsonObject
            {
                ["type"] = "paragraph", ["content"] = new JsonArray(new JsonObject { ["type"] = "text", ["text"] = line })
            }).ToArray())
    };

    private static string At(List<string> cells, int index) => index >= 0 && index < cells.Count ? cells[index].Trim() : "";

    /// <summary>The first worksheet as rows of cell texts, columns by their letters (empty cells kept as "").</summary>
    internal static List<List<string>> Read(Stream stream)
    {
        try
        {
            using var document = SpreadsheetDocument.Open(stream, false);
            var workbook = document.WorkbookPart ?? throw new BusinessRuleException("Content.ImportFile", "Dosya bir Excel çalışma kitabı değil.");
            var sheet = workbook.Workbook.Sheets?.Elements<Sheet>().FirstOrDefault()
                ?? throw new BusinessRuleException("Content.ImportFile", "Çalışma kitabında sayfa yok.");
            var part = (WorksheetPart)workbook.GetPartById(sheet.Id!.Value!);
            var shared = workbook.SharedStringTablePart?.SharedStringTable.Elements<SharedStringItem>().Select(x => x.InnerText).ToArray() ?? [];
            var result = new List<List<string>>();
            foreach (var row in part.Worksheet.Descendants<Row>())
            {
                var cells = new List<string>();
                foreach (var cell in row.Elements<Cell>())
                {
                    var column = ColumnIndex(cell.CellReference?.Value) ?? cells.Count;
                    while (cells.Count < column) cells.Add("");
                    var text = cell.DataType?.Value == CellValues.SharedString && int.TryParse(cell.CellValue?.Text, out var s) && s < shared.Length
                        ? shared[s]
                        : cell.DataType?.Value == CellValues.InlineString ? cell.InlineString?.InnerText ?? "" : cell.CellValue?.Text ?? "";
                    cells.Add(text);
                }
                result.Add(cells);
                if (result.Count > MaxRows + 1) break;
            }
            return result;
        }
        catch (Exception e) when (e is OpenXmlPackageException or InvalidDataException or FileFormatException)
        {
            throw new BusinessRuleException("Content.ImportFile", "Dosya okunamadı; .xlsx biçiminde kaydedin.");
        }
    }

    private static int? ColumnIndex(string? reference)
    {
        if (string.IsNullOrEmpty(reference)) return null;
        var index = 0;
        foreach (var c in reference.TakeWhile(char.IsLetter)) index = index * 26 + (char.ToUpperInvariant(c) - 'A' + 1);
        return index - 1;
    }

    /// <summary>An .xlsx with the header row and two example questions.</summary>
    public byte[] Template()
    {
        using var stream = new MemoryStream();
        using (var document = SpreadsheetDocument.Create(stream, SpreadsheetDocumentType.Workbook))
        {
            var workbook = document.AddWorkbookPart();
            workbook.Workbook = new Workbook();
            var sheetPart = workbook.AddNewPart<WorksheetPart>();
            var data = new SheetData();
            void Add(params string[] values) =>
                data.Append(new Row(values.Select(v => new Cell { DataType = CellValues.InlineString, InlineString = new InlineString(new Text(v)) })));
            Add(Columns);
            Add("Kesirlerde toplama", "Çoktan seçmeli", "1/2 + 1/4 = ?", "3/4", "2/6", "1/8", "", "", "A", "Paydaları eşitleyin.", "", "2", "Uygulama", "Alıştırma");
            Add("Asal sayı", "Doğru-Yanlış", "1 bir asal sayıdır.", "", "", "", "", "", "Yanlış", "", "", "1", "Hatırlama", "");
            sheetPart.Worksheet = new Worksheet(data);
            workbook.Workbook.AppendChild(new Sheets(new Sheet { Id = workbook.GetIdOfPart(sheetPart), SheetId = 1, Name = "Sorular" }));
            workbook.Workbook.Save();
        }
        return stream.ToArray();
    }
}
