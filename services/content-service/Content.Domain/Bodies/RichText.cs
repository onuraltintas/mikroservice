using System.Text.Json;
using System.Text.Json.Nodes;

namespace Content.Domain.Bodies;

/// <summary>
/// The rich text of every content body (question stem, choice, solution, stimulus text): a Tiptap/ProseMirror JSON
/// document limited to the nodes and marks below. Formulas are LaTeX strings (KaTeX; chemistry with mhchem
/// <c>\ce{}</c> and units with <c>\pu{}</c>); images point at uploaded assets; graphs (JSXGraph) and molecules
/// (Ketcher) are blocks with their own data. Anything else is a structure issue, so the student players only ever meet
/// these nodes (decision 07.12.2026, "soru-turleri-ve-editor-arastirmasi").
/// </summary>
public static class RichText
{
    public const int MaxDepth = 12;
    public const int MaxTextLength = 20_000;
    public const int MaxLatexLength = 4_000;
    public const int MaxAltLength = 500;
    public const int MaxBoardLength = 50_000;
    public const int MaxMoleculeLength = 100_000;

    public static readonly IReadOnlySet<string> Marks = new HashSet<string>(StringComparer.Ordinal)
    {
        "bold", "italic", "underline", "superscript", "subscript", "highlight"
    };

    /// <summary>Block nodes (direct children of the document, list items, table cells, quotes).</summary>
    public static readonly IReadOnlySet<string> Blocks = new HashSet<string>(StringComparer.Ordinal)
    {
        "paragraph", "heading", "bulletList", "orderedList", "premiseList", "blockquote", "table", "image",
        "blockMath", "graph", "molecule", "audio", "horizontalRule"
    };

    /// <summary>Inline nodes (children of paragraphs, headings and table cells' paragraphs).</summary>
    public static readonly IReadOnlySet<string> Inlines = new HashSet<string>(StringComparer.Ordinal)
    {
        "text", "hardBreak", "inlineMath", "gap", "hottext"
    };

    /// <summary>
    /// Checks one rich text document. <paramref name="inlineSlots"/> receives the ids of the gap and hottext nodes
    /// it meets, so a question can match them with its interaction.
    /// </summary>
    public static void Check(JsonNode? node, string path, BodyIssueList issues, ICollection<(string Kind, string Id, string Path)>? inlineSlots = null)
    {
        if (node is not JsonObject doc || Str(doc, "type") != "doc")
        {
            issues.Structure(path, "RichText.NotDocument", "Zengin metin bir belge (type: doc) olmalıdır.");
            return;
        }
        var content = doc["content"];
        if (content is null) return;
        if (content is not JsonArray blocks)
        {
            issues.Structure(path + ".content", "RichText.ContentNotList", "Belge içeriği bir liste olmalıdır.");
            return;
        }
        for (var i = 0; i < blocks.Count; i++) Block(blocks[i], $"{path}.content[{i}]", issues, inlineSlots, 1);
    }

    /// <summary>True when the document has no text, formula, image or other content at all.</summary>
    public static bool IsEmpty(JsonNode? node)
    {
        if (node is not JsonObject obj) return true;
        var type = Str(obj, "type");
        if (type == "text") return string.IsNullOrWhiteSpace(Str(obj, "text"));
        if (type is not ("doc" or "paragraph" or "heading" or "listItem" or "bulletList" or "orderedList" or "premiseList"
            or "blockquote" or "table" or "tableRow" or "tableCell" or "tableHeader" or "hardBreak" or "horizontalRule"))
            return false;
        return obj["content"] is not JsonArray children || children.All(IsEmpty);
    }

    private static void Block(JsonNode? node, string path, BodyIssueList issues, ICollection<(string, string, string)>? slots, int depth)
    {
        if (depth > MaxDepth)
        {
            issues.Structure(path, "RichText.TooDeep", $"Zengin metin en çok {MaxDepth} düzey iç içe olabilir.");
            return;
        }
        if (node is not JsonObject obj)
        {
            issues.Structure(path, "RichText.NodeInvalid", "Her düğüm bir nesne olmalıdır.");
            return;
        }
        var type = Str(obj, "type");
        switch (type)
        {
            case "paragraph":
                Inline(obj, path, issues, slots);
                break;
            case "heading":
                if (Int(obj["attrs"]?["level"]) is not (3 or 4))
                    issues.Structure(path + ".attrs.level", "RichText.HeadingLevel", "Soru içinde yalnız 3. ve 4. düzey başlık kullanılabilir.");
                Inline(obj, path, issues, slots);
                break;
            case "bulletList" or "orderedList" or "premiseList":
                Children(obj, path, issues, "listItem", child => Container(child.Node, child.Path, issues, slots, depth + 1));
                break;
            case "blockquote":
                Container(obj, path, issues, slots, depth + 1);
                break;
            case "table":
                Children(obj, path, issues, "tableRow", row =>
                    Children((JsonObject)row.Node, row.Path, issues, "tableCell|tableHeader",
                        cell => Container(cell.Node, cell.Path, issues, slots, depth + 2)));
                break;
            case "image":
                Image(obj, path, issues);
                break;
            case "blockMath":
                Latex(obj, path, issues);
                break;
            case "graph":
                Board(obj, path, issues);
                break;
            case "molecule":
                Molecule(obj, path, issues);
                break;
            case "audio":
                Asset(obj, path, issues, "RichText.AudioAsset", "Ses dosyası seçilmemiş.");
                break;
            case "horizontalRule":
                break;
            default:
                issues.Structure(path, "RichText.UnknownBlock", $"\"{type}\" bu editörde kullanılabilen bir blok değil.");
                break;
        }
    }

    private static void Container(JsonObject node, string path, BodyIssueList issues, ICollection<(string, string, string)>? slots, int depth)
    {
        if (node["content"] is null) return;
        if (node["content"] is not JsonArray blocks)
        {
            issues.Structure(path + ".content", "RichText.ContentNotList", "İçerik bir liste olmalıdır.");
            return;
        }
        for (var i = 0; i < blocks.Count; i++) Block(blocks[i], $"{path}.content[{i}]", issues, slots, depth);
    }

    private static void Children(JsonObject node, string path, BodyIssueList issues, string allowed, Action<(JsonObject Node, string Path)> each)
    {
        var kinds = allowed.Split('|');
        if (node["content"] is not JsonArray items) return;
        for (var i = 0; i < items.Count; i++)
        {
            var childPath = $"{path}.content[{i}]";
            if (items[i] is JsonObject child && kinds.Contains(Str(child, "type"))) each((child, childPath));
            else issues.Structure(childPath, "RichText.ChildInvalid", $"Burada yalnız {string.Join(" / ", kinds)} olabilir.");
        }
    }

    private static void Inline(JsonObject parent, string path, BodyIssueList issues, ICollection<(string, string, string)>? slots)
    {
        if (parent["content"] is null) return;
        if (parent["content"] is not JsonArray items)
        {
            issues.Structure(path + ".content", "RichText.ContentNotList", "İçerik bir liste olmalıdır.");
            return;
        }
        for (var i = 0; i < items.Count; i++)
        {
            var itemPath = $"{path}.content[{i}]";
            if (items[i] is not JsonObject item)
            {
                issues.Structure(itemPath, "RichText.NodeInvalid", "Her düğüm bir nesne olmalıdır.");
                continue;
            }
            var type = Str(item, "type");
            switch (type)
            {
                case "text":
                    var text = Str(item, "text");
                    if (text is null) issues.Structure(itemPath, "RichText.TextMissing", "Metin düğümünde metin yok.");
                    else if (text.Length > MaxTextLength) issues.Structure(itemPath, "RichText.TextTooLong", $"Bir metin parçası {MaxTextLength} karakteri aşamaz.");
                    MarksOf(item, itemPath, issues);
                    break;
                case "hardBreak":
                    break;
                case "inlineMath":
                    Latex(item, itemPath, issues);
                    break;
                case "gap" or "hottext":
                    var id = Str(item["attrs"], "id");
                    if (!Ids.IsValid(id)) issues.Structure(itemPath + ".attrs.id", "RichText.SlotId", Ids.Rule);
                    else slots?.Add((type, id!, itemPath));
                    if (type == "hottext" && string.IsNullOrWhiteSpace(Str(item["attrs"], "text")))
                        issues.Incomplete(itemPath, "RichText.HottextEmpty", "İşaretlenecek metin boş.");
                    break;
                default:
                    issues.Structure(itemPath, "RichText.UnknownInline", $"\"{type}\" satır içinde kullanılamaz.");
                    break;
            }
        }
    }

    private static void MarksOf(JsonObject text, string path, BodyIssueList issues)
    {
        if (text["marks"] is null) return;
        if (text["marks"] is not JsonArray marks)
        {
            issues.Structure(path + ".marks", "RichText.MarksNotList", "Biçimler bir liste olmalıdır.");
            return;
        }
        for (var i = 0; i < marks.Count; i++)
        {
            var mark = Str(marks[i], "type");
            if (mark is null || !Marks.Contains(mark))
                issues.Structure($"{path}.marks[{i}]", "RichText.UnknownMark", $"\"{mark}\" biçimi kullanılamaz.");
        }
    }

    private static void Latex(JsonObject node, string path, BodyIssueList issues)
    {
        var latex = Str(node["attrs"], "latex");
        if (string.IsNullOrWhiteSpace(latex)) issues.Incomplete(path, "RichText.FormulaEmpty", "Formül boş.");
        else if (latex.Length > MaxLatexLength) issues.Structure(path, "RichText.FormulaTooLong", $"Formül {MaxLatexLength} karakteri aşamaz.");
    }

    private static void Image(JsonObject node, string path, BodyIssueList issues)
    {
        Asset(node, path, issues, "RichText.ImageAsset", "Görsel seçilmemiş.");
        AltText(node, path, issues, "Görselin alternatif metni (görme engelli öğrenci için açıklama) yazılmalı.");
        if (node["attrs"]?["width"] is { } width && Int(width) is not (>= 10 and <= 100))
            issues.Structure(path + ".attrs.width", "RichText.ImageWidth", "Görsel genişliği yüzde 10–100 arasında olmalıdır.");
    }

    /// <summary>A JSXGraph board: the editor stores its construction as JSON; the player draws it.</summary>
    private static void Board(JsonObject node, string path, BodyIssueList issues)
    {
        var board = node["attrs"]?["board"];
        if (board is not JsonObject) issues.Structure(path + ".attrs.board", "RichText.GraphBoard", "Grafik tanımı bir nesne olmalıdır.");
        else if (board.ToJsonString().Length > MaxBoardLength) issues.Structure(path, "RichText.GraphTooLarge", "Grafik tanımı çok büyük.");
        AltText(node, path, issues, "Grafiğin alternatif metni yazılmalı.");
    }

    /// <summary>A Ketcher molecule: MDL molfile (or KET) for editing, SMILES for search and comparison.</summary>
    private static void Molecule(JsonObject node, string path, BodyIssueList issues)
    {
        var structure = Str(node["attrs"], "structure");
        if (string.IsNullOrWhiteSpace(structure)) issues.Incomplete(path, "RichText.MoleculeEmpty", "Molekül çizilmemiş.");
        else if (structure.Length > MaxMoleculeLength) issues.Structure(path, "RichText.MoleculeTooLarge", "Molekül tanımı çok büyük.");
        AltText(node, path, issues, "Molekülün alternatif metni (adı ya da formülü) yazılmalı.");
    }

    private static void Asset(JsonObject node, string path, BodyIssueList issues, string code, string message)
    {
        if (!Guid.TryParse(Str(node["attrs"], "assetId"), out var id) || id == Guid.Empty) issues.Incomplete(path + ".attrs.assetId", code, message);
    }

    private static void AltText(JsonObject node, string path, BodyIssueList issues, string message)
    {
        var alt = Str(node["attrs"], "alt");
        if (string.IsNullOrWhiteSpace(alt)) issues.Incomplete(path + ".attrs.alt", "RichText.AltMissing", message);
        else if (alt.Length > MaxAltLength) issues.Structure(path + ".attrs.alt", "RichText.AltTooLong", $"Alternatif metin {MaxAltLength} karakteri aşamaz.");
    }

    internal static string? Str(JsonNode? node, string name) =>
        node is JsonObject obj && obj[name] is JsonValue value && value.GetValueKind() == JsonValueKind.String ? value.GetValue<string>() : null;

    internal static int? Int(JsonNode? node) =>
        node is JsonValue value && value.GetValueKind() == JsonValueKind.Number && value.TryGetValue<int>(out var number) ? number : null;
}

/// <summary>Ids inside a body (choices, gaps, regions): short and URL-safe so answers can refer to them.</summary>
public static class Ids
{
    public const string Rule = "Kimlik 1–40 karakter olmalı; harf, rakam, tire ve alt çizgi içerebilir.";

    public static bool IsValid(string? id) =>
        id is { Length: >= 1 and <= 40 } && id.All(c => c is >= 'a' and <= 'z' or >= 'A' and <= 'Z' or >= '0' and <= '9' or '-' or '_');
}
