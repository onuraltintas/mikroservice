using System.Text.Json;
using System.Text.Json.Nodes;

namespace Content.Domain.Bodies;

/// <summary>
/// The body of a question, schema 1 (<c>question/1</c>):
/// <code>
/// { "stem": doc, "stimulus": {"contentId","versionNo"}?, "parameters": [...]?, "parts": [part, ...],
///   "solution": doc?, "hint": doc? }
/// part = { "id", "prompt": doc?, "points", "interaction": { "type", ...type fields } }
/// </code>
/// One part is an ordinary question; several parts make a multi-part question (a, b, c), each with its own
/// interaction. The interaction types are the catalogue of the 07.12.2026 decision; each carries its correct answer
/// and scoring rule here, and its player in the learning service reads the same fields.
/// </summary>
public static class QuestionBody
{
    public const int SchemaVersion = 1;
    public const int MaxParts = 10;
    public const int MaxOptions = 30;
    public const int MaxParameters = 10;

    /// <summary>The interaction types and whether the platform scores them itself.</summary>
    public static readonly IReadOnlyDictionary<string, bool> Interactions = new Dictionary<string, bool>(StringComparer.Ordinal)
    {
        ["single"] = true, ["multiple"] = true, ["trueFalse"] = true, ["trueFalseTable"] = true,
        ["gapText"] = true, ["gapSelect"] = true, ["gapDrag"] = true, ["gapMath"] = true,
        ["match"] = true, ["classify"] = true, ["order"] = true,
        ["shortText"] = true, ["numeric"] = true, ["expression"] = true, ["essay"] = false,
        ["hotspot"] = true, ["imageLabel"] = true, ["hottext"] = true,
        ["plot"] = true, ["geometry"] = true, ["numberLine"] = true, ["chart"] = true, ["chemFormula"] = true, ["molecule"] = true,
        ["audio"] = false, ["upload"] = false
    };

    public static BodyIssueList Check(JsonNode? body)
    {
        var issues = new BodyIssueList();
        if (body is not JsonObject root)
        {
            issues.Structure("$", "Question.NotObject", "Soru gövdesi bir nesne olmalıdır.");
            return issues;
        }

        var stemSlots = new List<(string Kind, string Id, string Path)>();
        RichText.Check(root["stem"], "$.stem", issues, stemSlots);
        if (root["stem"] is JsonObject && RichText.IsEmpty(root["stem"])) issues.Incomplete("$.stem", "Question.StemEmpty", "Soru kökü boş.");
        foreach (var optional in new[] { "solution", "hint" })
            if (root[optional] is not null) RichText.Check(root[optional], "$." + optional, issues);
        Stimulus(root["stimulus"], issues);
        var parameters = Parameters(root["parameters"], issues);

        if (root["parts"] is not JsonArray parts)
        {
            issues.Structure("$.parts", "Question.PartsMissing", "Soruda en az bir bölüm (parts) olmalıdır.");
            return issues;
        }
        if (parts.Count == 0) issues.Incomplete("$.parts", "Question.NoParts", "Soruya bir yanıt türü ekleyin.");
        if (parts.Count > MaxParts) issues.Structure("$.parts", "Question.TooManyParts", $"Bir soru en çok {MaxParts} bölümden oluşabilir.");
        var partIds = new HashSet<string>(StringComparer.Ordinal);
        for (var i = 0; i < parts.Count; i++)
        {
            var path = $"$.parts[{i}]";
            if (parts[i] is not JsonObject part)
            {
                issues.Structure(path, "Question.PartInvalid", "Her bölüm bir nesne olmalıdır.");
                continue;
            }
            var id = RichText.Str(part, "id");
            if (!Ids.IsValid(id)) issues.Structure(path + ".id", "Question.PartId", Ids.Rule);
            else if (!partIds.Add(id!)) issues.Structure(path + ".id", "Question.PartIdTaken", "Bölüm kimlikleri benzersiz olmalıdır.");
            var slots = new List<(string Kind, string Id, string Path)>(parts.Count == 1 ? stemSlots : []);
            if (part["prompt"] is not null) RichText.Check(part["prompt"], path + ".prompt", issues, slots);
            var points = Num(part["points"]);
            if (points is null) issues.Structure(path + ".points", "Question.PointsMissing", "Bölümün puanı bir sayı olmalıdır.");
            else if (points is <= 0 or > 100) issues.Structure(path + ".points", "Question.PointsRange", "Bölüm puanı 0'dan büyük, en çok 100 olmalıdır.");
            Interaction(part["interaction"], path + ".interaction", issues, slots, parameters);
        }
        return issues;
    }

    private static void Stimulus(JsonNode? node, BodyIssueList issues)
    {
        if (node is null) return;
        if (node is not JsonObject obj || !Guid.TryParse(RichText.Str(obj, "contentId"), out var id) || id == Guid.Empty
            || RichText.Int(obj["versionNo"]) is not (>= 1))
            issues.Structure("$.stimulus", "Question.StimulusRef", "Bağlam bağlantısı bir içerik kimliği ve sürüm numarası (contentId, versionNo) olmalıdır.");
    }

    private static HashSet<string> Parameters(JsonNode? node, BodyIssueList issues)
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        if (node is null) return names;
        if (node is not JsonArray list)
        {
            issues.Structure("$.parameters", "Question.ParametersNotList", "Parametreler bir liste olmalıdır.");
            return names;
        }
        if (list.Count > MaxParameters) issues.Structure("$.parameters", "Question.TooManyParameters", $"En çok {MaxParameters} parametre tanımlanabilir.");
        for (var i = 0; i < list.Count; i++)
        {
            var path = $"$.parameters[{i}]";
            var name = RichText.Str(list[i], "name");
            if (name is not { Length: >= 1 and <= 10 } || !char.IsAsciiLetter(name[0]) || !name.All(char.IsAsciiLetterOrDigit))
                issues.Structure(path + ".name", "Question.ParameterName", "Parametre adı harfle başlamalı; en çok 10 harf ya da rakam.");
            else if (!names.Add(name)) issues.Structure(path + ".name", "Question.ParameterTaken", "Parametre adları benzersiz olmalıdır.");
            var (min, max, step) = (Num(list[i]?["min"]), Num(list[i]?["max"]), Num(list[i]?["step"]));
            if (min is null || max is null || step is null || min >= max || step <= 0)
                issues.Structure(path, "Question.ParameterRange", "Parametrede en küçük < en büyük değer ve 0'dan büyük adım olmalıdır.");
        }
        return names;
    }

    private static void Interaction(JsonNode? node, string path, BodyIssueList issues, List<(string Kind, string Id, string Path)> slots, HashSet<string> parameters)
    {
        if (node is not JsonObject obj)
        {
            issues.Structure(path, "Question.InteractionMissing", "Bölümün bir yanıt türü (interaction) olmalıdır.");
            return;
        }
        var type = RichText.Str(obj, "type");
        if (type is null || !Interactions.ContainsKey(type))
        {
            issues.Structure(path + ".type", "Question.InteractionType", $"\"{type}\" bilinen bir yanıt türü değil.");
            return;
        }
        var r = new Reader(obj, path, issues);
        switch (type)
        {
            case "single":
            {
                var choices = r.Items("choices", min: 2);
                r.OneOf("correct", choices, "Doğru şık seçilmemiş.");
                r.Bool("shuffle", required: false);
                break;
            }
            case "multiple":
            {
                var choices = r.Items("choices", min: 2);
                r.SomeOf("correct", choices, "Doğru şıklar seçilmemiş.");
                r.Enum("scoring", ["allOrNothing", "partial"]);
                r.Bool("shuffle", required: false);
                break;
            }
            case "trueFalse":
                r.Bool("correct", required: true, missing: "Doğru ya da yanlış seçilmemiş.");
                break;
            case "trueFalseTable":
            {
                var statements = r.Items("statements", min: 1);
                r.Map("correct", statements, value => value is JsonValue v && v.GetValueKind() is JsonValueKind.True or JsonValueKind.False,
                    "Her ifade için doğru ya da yanlış seçilmeli.");
                r.Enum("scoring", ["allOrNothing", "partial"]);
                break;
            }
            case "gapText":
                r.Gaps(slots, gap => gap.Strings("accepted", "Kabul edilen en az bir yanıt yazılmalı."), extra: gap =>
                {
                    gap.Bool("caseSensitive", required: false);
                    gap.Bool("ignoreTurkishLetters", required: false);
                });
                break;
            case "gapSelect":
                r.Gaps(slots, gap =>
                {
                    var count = gap.Strings("options", "Seçenekler yazılmalı.", min: 2);
                    var correct = RichText.Int(gap.Node["correct"]);
                    if (correct is null) gap.Incomplete("correct", "Question.GapCorrect", "Doğru seçenek seçilmemiş.");
                    else if (correct < 0 || correct >= count) gap.Structure("correct", "Question.GapCorrectRange", "Doğru seçenek listede yok.");
                });
                break;
            case "gapDrag":
            {
                var tokens = r.Items("tokens", min: 1);
                r.Gaps(slots, gap => gap.Ref("correct", tokens, "Boşluğa gelecek kart seçilmemiş."));
                r.Bool("reuseTokens", required: false);
                break;
            }
            case "gapMath":
                r.Gaps(slots, gap =>
                {
                    gap.Latex("answer", "Boşluğun doğru ifadesi yazılmamış.");
                    gap.Enum("check", ["equivalent", "exact"]);
                });
                break;
            case "match":
            {
                var left = r.Items("left", min: 1);
                var right = r.Items("right", min: 1);
                r.Pairs("pairs", left, right);
                r.Bool("oneToMany", required: false);
                r.Enum("scoring", ["allOrNothing", "partial"]);
                break;
            }
            case "classify":
            {
                var categories = r.Items("categories", min: 2);
                var items = r.Items("items", min: 1);
                r.Map("correct", items, value => value is JsonValue v && v.GetValueKind() == JsonValueKind.String && categories.Contains(v.GetValue<string>()),
                    "Her öğenin grubu seçilmeli.");
                r.Enum("scoring", ["allOrNothing", "partial"]);
                break;
            }
            case "order":
            {
                var items = r.Items("items", min: 2);
                r.Permutation("correctOrder", items);
                r.Enum("scoring", ["allOrNothing", "partial"]);
                break;
            }
            case "shortText":
                r.Strings("accepted", "Kabul edilen en az bir yanıt yazılmalı.");
                r.Bool("caseSensitive", required: false);
                r.Bool("ignoreTurkishLetters", required: false);
                break;
            case "numeric":
                r.NumericAnswer(parameters);
                break;
            case "expression":
                r.Latex("answer", "Doğru ifade yazılmamış.");
                r.Enum("check", ["equivalent", "exact"]);
                break;
            case "essay":
                r.IntRange("maxWords", 1, 5000, required: false);
                r.Rubric();
                break;
            case "hotspot":
            {
                r.Image("image");
                var regions = r.Regions("regions");
                r.SomeOf("correct", regions, "Doğru bölge seçilmemiş.");
                r.IntRange("maxSelect", 1, MaxOptions, required: false);
                break;
            }
            case "imageLabel":
                r.ImageLabel();
                break;
            case "hottext":
            {
                var ids = slots.Where(slot => slot.Kind == "hottext").Select(slot => slot.Id).ToHashSet(StringComparer.Ordinal);
                if (ids.Count == 0) r.Incomplete("", "Question.NoHottext", "Metinde işaretlenebilecek sözcük ya da cümle seçilmemiş.");
                r.SomeOf("correct", ids, "Doğru işaretlenecek yerler seçilmemiş.");
                r.IntRange("maxSelect", 1, MaxOptions, required: false);
                break;
            }
            case "plot":
                r.Board("board");
                r.Expected("expected", ["point", "line", "segment", "ray", "circle", "parabola", "function"]);
                r.NumberRange("tolerance", 0, 1000, required: false);
                break;
            case "geometry":
                r.Board("board");
                r.Expected("expected", ["point", "segment", "line", "ray", "circle", "polygon", "angle", "midpoint", "perpendicular", "parallel"]);
                r.NumberRange("tolerance", 0, 1000, required: false);
                break;
            case "numberLine":
                r.NumberLine();
                break;
            case "chart":
                r.Chart();
                break;
            case "chemFormula":
                r.Text("answer", 500, "Doğru formül ya da denklem yazılmamış (mhchem, ör. 2H2 + O2 -> 2H2O).");
                r.Enum("check", ["exact", "sameSpecies"]);
                break;
            case "molecule":
                r.Text("answer", 5000, "Doğru molekül çizilmemiş.");
                r.Enum("check", ["sameStructure", "sameFormula"]);
                break;
            case "audio":
                r.IntRange("maxSeconds", 5, 600, required: true);
                r.Rubric();
                break;
            case "upload":
                r.Upload();
                r.Rubric();
                break;
        }
    }

    internal static double? Num(JsonNode? node) =>
        node is JsonValue value && value.GetValueKind() == JsonValueKind.Number
            ? value.TryGetValue<double>(out var number) ? number : double.Parse(value.ToJsonString(), System.Globalization.CultureInfo.InvariantCulture)
            : null;
}
