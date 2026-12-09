using System.Text.Json.Nodes;

namespace Content.Domain.Bodies;

/// <summary>
/// ADR-002 F4 (09.12.2026): interactive content, schema 1.
/// <code>
/// html5/1: { "assetId", "aspectRatio": "16:9" | "4:3" | "1:1" | "9:16"?, "description": doc? }
/// h5p/1:   { "assetId", "description": doc? }
/// game/1:  { "template": "memory" | "flashcards" | "wordSearch", "instructions": doc?, "timeLimitSeconds": int?, …template fields }
///   memory:     "pairs": [{"a","b"}] (2–20 pairs to match)
///   flashcards: "cards": [{"front","back"}] (1–100)
///   wordSearch: "words": ["…"] (3–20 words, 3–12 Turkish letters), "size": 8–16
/// </code>
/// Template games are played by the platform's own players (no package, no sandbox).
/// </summary>
public static class ActivityBodies
{
    public static readonly string[] Ratios = ["16:9", "4:3", "1:1", "9:16"];
    public static readonly string[] Templates = ["memory", "flashcards", "wordSearch"];
    public const int MaxText = 200;

    public static BodyIssueList Html5(JsonNode? body)
    {
        var issues = Package(body, "Html5", "Etkinlik paketi (ZIP) yüklenmemiş.");
        if (body is JsonObject root && root["aspectRatio"] is not null && !Ratios.Contains(RichText.Str(root, "aspectRatio")))
            issues.Structure("$.aspectRatio", "Html5.Ratio", "En-boy oranı 16:9, 4:3, 1:1 ya da 9:16 olmalıdır.");
        return issues;
    }

    public static BodyIssueList H5P(JsonNode? body) => Package(body, "H5P", "H5P dosyası yüklenmemiş.");

    public static BodyIssueList Game(JsonNode? body)
    {
        var issues = new BodyIssueList();
        if (body is not JsonObject root) { issues.Structure("$", "Game.NotObject", "Oyun gövdesi bir nesne olmalıdır."); return issues; }
        if (root["instructions"] is not null) RichText.Check(root["instructions"], "$.instructions", issues);
        if (root["timeLimitSeconds"] is not null && RichText.Int(root["timeLimitSeconds"]) is not (>= 10 and <= 3600))
            issues.Structure("$.timeLimitSeconds", "Game.Time", "Süre 10–3600 saniye olmalıdır.");
        switch (RichText.Str(root, "template"))
        {
            case "memory": Pairs(root, "pairs", "a", "b", 2, 20, "Eşleşecek en az 2 çift yazılmalı.", issues); break;
            case "flashcards": Pairs(root, "cards", "front", "back", 1, 100, "En az bir kart yazılmalı.", issues); break;
            case "wordSearch":
                var size = RichText.Int(root["size"]) ?? 12;
                if (size is < 8 or > 16) issues.Structure("$.size", "Game.Size", "Bulmaca boyutu 8–16 olmalıdır.");
                if (root["words"] is not JsonArray words) { issues.Incomplete("$.words", "Game.Words", "En az 3 sözcük yazılmalı."); break; }
                if (words.Count is < 3 or > 20) issues.Incomplete("$.words", "Game.Words", "3–20 sözcük yazılmalı.");
                var seen = new HashSet<string>(StringComparer.Create(new System.Globalization.CultureInfo("tr-TR"), ignoreCase: true));
                for (var i = 0; i < words.Count; i++)
                {
                    var word = (words[i] as JsonValue)?.TryGetValue<string>(out var w) == true ? w.Trim() : null;
                    if (word is null || word.Length < 3 || word.Length > Math.Min(12, size) || !word.All(char.IsLetter))
                        issues.Structure($"$.words[{i}]", "Game.Word", $"Sözcük 3–{Math.Min(12, size)} harf olmalı, yalnız harf içermeli.");
                    else if (!seen.Add(word)) issues.Structure($"$.words[{i}]", "Game.WordTaken", "Aynı sözcük iki kez var.");
                }
                break;
            default:
                issues.Structure("$.template", "Game.Template", "Oyun şablonu memory, flashcards ya da wordSearch olmalıdır.");
                break;
        }
        return issues;
    }

    private static void Pairs(JsonObject root, string field, string left, string right, int min, int max, string missing, BodyIssueList issues)
    {
        if (root[field] is not JsonArray list) { issues.Incomplete("$." + field, "Game.Items", missing); return; }
        if (list.Count < min) issues.Incomplete("$." + field, "Game.Items", missing);
        if (list.Count > max) issues.Structure("$." + field, "Game.TooMany", $"En çok {max} öğe olabilir.");
        for (var i = 0; i < list.Count; i++)
            foreach (var side in new[] { left, right })
            {
                var text = RichText.Str(list[i], side);
                if (string.IsNullOrWhiteSpace(text)) issues.Incomplete($"$.{field}[{i}].{side}", "Game.TextEmpty", "Boş kalamaz.");
                else if (text.Length > MaxText) issues.Structure($"$.{field}[{i}].{side}", "Game.TextLong", $"En çok {MaxText} karakter olabilir.");
            }
    }

    private static BodyIssueList Package(JsonNode? body, string name, string missing)
    {
        var issues = new BodyIssueList();
        if (body is not JsonObject root) { issues.Structure("$", name + ".NotObject", "Gövde bir nesne olmalıdır."); return issues; }
        if (root["assetId"] is null) issues.Incomplete("$.assetId", name + ".FileMissing", missing);
        else if (!Guid.TryParse(RichText.Str(root, "assetId"), out var id) || id == Guid.Empty) issues.Structure("$.assetId", name + ".FileInvalid", "Dosya kimliği geçersiz.");
        if (root["description"] is not null) RichText.Check(root["description"], "$.description", issues);
        return issues;
    }
}
