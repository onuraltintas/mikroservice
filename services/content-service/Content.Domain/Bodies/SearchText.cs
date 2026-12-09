using System.Text;
using System.Text.Json.Nodes;

namespace Content.Domain.Bodies;

/// <summary>
/// ADR-005 A3: the words of a lesson page as Markdown, for the search index (source search for "kaynaklı soru-cevap").
/// Only the page's own text blocks: embedded items (questions, videos) are indexed on their own or not at all, and an
/// answer key never reaches the index.
/// </summary>
public static class SearchText
{
    public static string OfLesson(string title, JsonNode? body)
    {
        var text = new StringBuilder().Append("# ").AppendLine(title.Trim()).AppendLine();
        foreach (var block in body?["blocks"] as JsonArray ?? [])
            if (RichText.Str(block, "type") == "text") Blocks(block!["content"]?["content"] as JsonArray, text, 0);
        return text.ToString().TrimEnd() + "\n";
    }

    private static void Blocks(JsonArray? nodes, StringBuilder text, int depth)
    {
        foreach (var node in nodes ?? [])
        {
            if (node is not JsonObject item) continue;
            switch (RichText.Str(item, "type"))
            {
                case "heading":
                    // The page title is level 1; the editor's headings are levels 3 and 4, which sit right below it here.
                    var level = Math.Clamp((RichText.Int(item["attrs"]?["level"]) ?? 3) - 1, 2, 6);
                    text.Append(new string('#', level)).Append(' ').AppendLine(Inline(item)).AppendLine();
                    break;
                case "paragraph":
                    var line = Inline(item);
                    if (line.Length > 0) text.Append(new string(' ', depth * 2)).AppendLine(line).AppendLine();
                    break;
                case "bulletList" or "orderedList" or "premiseList":
                    foreach (var entry in item["content"] as JsonArray ?? [])
                    {
                        var inner = new StringBuilder();
                        Blocks(entry?["content"] as JsonArray, inner, 0);
                        var value = inner.ToString().Trim().Replace("\n\n", "\n");
                        if (value.Length > 0) text.Append(new string(' ', depth * 2)).Append("- ").AppendLine(value.Replace("\n", "\n" + new string(' ', depth * 2 + 2)));
                    }
                    text.AppendLine();
                    break;
                case "blockMath":
                    if (RichText.Str(item["attrs"], "latex") is { Length: > 0 } latex) text.Append("$$").Append(latex).AppendLine("$$").AppendLine();
                    break;
                case "table":
                    foreach (var row in item["content"] as JsonArray ?? [])
                        text.Append("| ").Append(string.Join(" | ", (row?["content"] as JsonArray ?? []).Select(cell =>
                        {
                            var inner = new StringBuilder();
                            Blocks(cell?["content"] as JsonArray, inner, 0);
                            return inner.ToString().Trim().Replace("\n", " ").Replace("|", "/");
                        }))).AppendLine(" |");
                    text.AppendLine();
                    break;
                case "image" or "graph" or "molecule":
                    // What a student who cannot see the figure is told.
                    if (RichText.Str(item["attrs"], "alt") is { Length: > 0 } alt) text.Append("[Görsel: ").Append(alt).AppendLine("]").AppendLine();
                    break;
                default:
                    Blocks(item["content"] as JsonArray, text, depth);
                    break;
            }
        }
    }

    private static string Inline(JsonObject block)
    {
        var line = new StringBuilder();
        foreach (var node in block["content"] as JsonArray ?? [])
            switch (RichText.Str(node, "type"))
            {
                case "text": line.Append(RichText.Str(node, "text")); break;
                case "hardBreak": line.Append(' '); break;
                case "inlineMath": line.Append('$').Append(RichText.Str(node!["attrs"], "latex")).Append('$'); break;
            }
        return line.ToString().Trim();
    }
}
