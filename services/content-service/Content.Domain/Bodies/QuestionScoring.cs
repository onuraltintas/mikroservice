using System.Globalization;
using System.Text.Json.Nodes;

namespace Content.Domain.Bodies;

/// <summary>The score of one part. <paramref name="Manual"/>: a person scores it (essay, audio, upload, or an answer the rules cannot judge).</summary>
public sealed record PartScore(string PartId, double Score, double Max, bool? Correct, bool Manual);

/// <summary>The score of an answer to one question version.</summary>
public sealed record QuestionScore(double Score, double Max, IReadOnlyList<PartScore> Parts)
{
    public bool NeedsManual => Parts.Any(p => p.Manual);
}

/// <summary>
/// ADR-002 F5 (09.12.2026), rule 7: answers are scored on the server, where the key stays. One response per part, keyed by the
/// part id (<c>{"parts": {"p1": answer}}</c>); the answer's shape follows the interaction (choice id, list of ids, map, text,
/// number). "partial" scoring gives the share of right items; "allOrNothing" (the default for choices) all or nothing.
/// Drawing, expression equivalence and molecule structure answers that are not an exact match go to a person.
/// </summary>
public static class QuestionScoring
{
    private static readonly CultureInfo Turkish = new("tr-TR");

    public static QuestionScore Score(JsonNode? body, JsonNode? response)
    {
        var parts = new List<PartScore>();
        foreach (var part in body?["parts"] as JsonArray ?? [])
        {
            var id = RichText.Str(part, "id") ?? "";
            var max = QuestionBody.Num(part?["points"]) ?? 1;
            var interaction = part?["interaction"] as JsonObject ?? [];
            var answer = response?["parts"]?[id];
            var (share, manual) = answer is null && !IsManual(interaction) ? (0, false) : Share(interaction, answer);
            var score = manual ? 0 : Math.Round(share * max, 4);
            parts.Add(new PartScore(id, score, max, manual ? null : share >= 0.9999, manual));
        }
        return new QuestionScore(parts.Sum(p => p.Score), parts.Sum(p => p.Max), parts);
    }

    private static bool IsManual(JsonObject interaction) => RichText.Str(interaction, "type") is "essay" or "audio" or "upload";

    /// <summary>The share of the part's points (0–1), or manual.</summary>
    private static (double Share, bool Manual) Share(JsonObject i, JsonNode? a)
    {
        var partial = RichText.Str(i, "scoring") == "partial";
        switch (RichText.Str(i, "type"))
        {
            case "single": return (Str(a) is { } s && s == RichText.Str(i, "correct") ? 1 : 0, false);
            case "trueFalse": return (a is JsonValue v && Bool(v) is { } b && i["correct"] is JsonValue c && Bool(c) == b ? 1 : 0, false);
            case "multiple": return (SetShare(Strings(i["correct"]), Strings(a), partial), false);
            case "hottext": case "hotspot": return (SetShare(Strings(i["correct"]), Strings(a), partial: true), false);
            case "trueFalseTable": return (MapShare(i["correct"] as JsonObject, a as JsonObject, (k, g) => g is JsonValue gv && Bool(gv) is { } gb && k is JsonValue kv && Bool(kv) == gb, partial), false);
            case "classify": return (MapShare(i["correct"] as JsonObject, a as JsonObject, (k, g) => Str(k) is { } ks && ks == Str(g), partial), false);
            case "order":
            {
                var right = Strings(i["correctOrder"]); var given = Strings(a);
                if (right.Count == 0) return (0, false);
                var inPlace = right.Where((x, k) => k < given.Count && given[k] == x).Count();
                return (partial ? (double)inPlace / right.Count : inPlace == right.Count && given.Count == right.Count ? 1 : 0, false);
            }
            case "match":
            {
                var right = Pairs(i["pairs"]); var given = Pairs(a);
                if (right.Count == 0) return (0, false);
                var hits = given.Count(right.Contains); var wrong = given.Count - hits;
                var share = Math.Max(0, (double)(hits - wrong) / right.Count);
                return (partial ? share : hits == right.Count && wrong == 0 ? 1 : 0, false);
            }
            case "shortText": return (TextMatch(Str(a), i) ? 1 : 0, false);
            case "numeric": return (NumberMatch(a, i) ? 1 : 0, false);
            case "chemFormula":
            {
                var given = Str(a); var right = RichText.Str(i, "answer");
                if (given is null || right is null) return (0, false);
                if (Squash(given) == Squash(right)) return (1, false);
                return RichText.Str(i, "check") == "sameSpecies" && Species(given) == Species(right) ? (1, false) : (0, false);
            }
            case "expression": case "molecule":
            {
                var given = Str(a); var right = RichText.Str(i, "answer");
                if (given is null || right is null) return (0, false);
                if (Squash(given) == Squash(right)) return (1, false);
                // Equivalent forms (2x+2 = 2(x+1)) and the same structure drawn differently need a computer algebra system or a chemistry engine.
                return RichText.Str(i, "check") is "exact" or "sameFormula" ? (0, false) : (0, true);
            }
            case "gapText": case "gapSelect": case "gapDrag": case "gapMath":
            {
                var gaps = i["gaps"] as JsonArray ?? []; var given = a as JsonObject ?? [];
                if (gaps.Count == 0) return (0, false);
                var type = RichText.Str(i, "type");
                double hits = 0; var manual = false;
                foreach (var gap in gaps.OfType<JsonObject>())
                {
                    var g = given[RichText.Str(gap, "id") ?? ""];
                    var ok = type switch
                    {
                        "gapText" => TextMatch(Str(g), gap),
                        "gapSelect" => g is JsonValue gv && gv.TryGetValue<int>(out var index) && index == RichText.Int(gap["correct"]),
                        "gapDrag" => Str(g) is { } t && t == RichText.Str(gap, "correct"),
                        _ => Str(g) is { } m && RichText.Str(gap, "answer") is { } r && Squash(m) == Squash(r)
                    };
                    if (!ok && type == "gapMath" && Str(g) is not null && RichText.Str(gap, "check") != "exact") manual = true;
                    if (ok) hits++;
                }
                if (manual) return (0, true);
                return (partial || type is "gapText" or "gapSelect" or "gapDrag" ? hits / gaps.Count : hits == gaps.Count ? 1 : 0, false);
            }
            case "imageLabel":
            {
                var targets = i["targets"] as JsonArray ?? []; var given = a as JsonObject ?? []; var mode = RichText.Str(i, "mode");
                if (targets.Count == 0) return (0, false);
                double hits = targets.OfType<JsonObject>().Count(t =>
                {
                    var g = given[RichText.Str(t, "id") ?? ""];
                    return mode switch
                    {
                        "select" => g is JsonValue gv && gv.TryGetValue<int>(out var index) && index == RichText.Int(t["correct"]),
                        "drag" => Str(g) is { } s && s == RichText.Str(t, "correct"),
                        _ => TextMatch(Str(g), t)
                    };
                });
                return (hits / targets.Count, false);
            }
            case "numberLine":
            {
                var expected = i["expected"] as JsonArray ?? []; var given = a as JsonArray ?? [];
                if (expected.Count == 0) return (0, false);
                var step = QuestionBody.Num(i["step"]) ?? 1; var tolerance = step / 2;
                double hits = expected.Count(e => given.Any(g => RichText.Str(e, "kind") == RichText.Str(g, "kind") && (RichText.Str(e, "kind") == "interval"
                    ? Near(e?["from"], g?["from"], tolerance) && Near(e?["to"], g?["to"], tolerance)
                    : Near(e?["value"], g?["value"], tolerance))));
                var extra = Math.Max(0, given.Count - expected.Count);
                return (Math.Max(0, (hits - extra) / expected.Count), false);
            }
            case "chart":
            {
                var right = (i["answer"] as JsonArray ?? []).Select(QuestionBody.Num).ToArray(); var given = (a as JsonArray ?? []).Select(QuestionBody.Num).ToArray();
                if (right.Length == 0) return (0, false);
                var tolerance = QuestionBody.Num(i["tolerance"]) ?? 0;
                double hits = right.Where((r, k) => k < given.Length && r is { } rv && given[k] is { } gv && Math.Abs(rv - gv) <= tolerance + 1e-9).Count();
                return (hits / right.Length, false);
            }
            case "plot": case "geometry":
                // Drawings are compared by the player within the tolerance; here they go to a person until that comparison is shared.
                return (0, true);
            default:
                return (0, true);
        }
    }

    private static bool Near(JsonNode? a, JsonNode? b, double tolerance) =>
        QuestionBody.Num(a) is { } x && QuestionBody.Num(b) is { } y && Math.Abs(x - y) <= tolerance + 1e-9;

    private static bool TextMatch(string? given, JsonObject rules)
    {
        if (given is null) return false;
        var caseSensitive = rules["caseSensitive"] is JsonValue c && Bool(c) == true;
        var ignoreLetters = rules["ignoreTurkishLetters"] is JsonValue l && Bool(l) == true;
        string Norm(string s)
        {
            s = string.Join(' ', s.Trim().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
            if (!caseSensitive) s = s.ToLower(Turkish);
            if (ignoreLetters) s = new string(s.Select(ch => ch switch { 'ç' => 'c', 'ğ' => 'g', 'ı' => 'i', 'ö' => 'o', 'ş' => 's', 'ü' => 'u',
                'Ç' => 'C', 'Ğ' => 'G', 'İ' => 'I', 'Ö' => 'O', 'Ş' => 'S', 'Ü' => 'U', _ => ch }).ToArray());
            return s;
        }
        return Strings(rules["accepted"]).Any(x => Norm(x) == Norm(given));
    }

    private static bool NumberMatch(JsonNode? a, JsonObject i)
    {
        var given = a is JsonValue v && v.TryGetValue<string>(out var text)
            ? double.TryParse(text.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed) ? parsed : (double?)null
            : QuestionBody.Num(a);
        // A formula answer (parametric question) is computed by the player with the student's parameter values.
        if (given is null || QuestionBody.Num(i["answer"]) is not { } right) return false;
        var tolerance = QuestionBody.Num(i["tolerance"]) ?? 0;
        var allowed = RichText.Str(i, "toleranceKind") == "percent" ? Math.Abs(right) * tolerance / 100 : tolerance;
        return Math.Abs(given.Value - right) <= allowed + 1e-9;
    }

    private static double SetShare(IReadOnlyList<string> right, IReadOnlyList<string> given, bool partial)
    {
        if (right.Count == 0) return 0;
        var set = right.ToHashSet(); var hits = given.Distinct().Count(set.Contains); var wrong = given.Distinct().Count() - hits;
        return partial ? Math.Max(0, (double)(hits - wrong) / right.Count) : hits == right.Count && wrong == 0 ? 1 : 0;
    }

    private static double MapShare(JsonObject? right, JsonObject? given, Func<JsonNode?, JsonNode?, bool> same, bool partial)
    {
        if (right is null || right.Count == 0) return 0;
        var hits = right.Count(kv => same(kv.Value, given?[kv.Key]));
        return partial ? (double)hits / right.Count : hits == right.Count ? 1 : 0;
    }

    private static string? Str(JsonNode? node) => node is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;
    private static bool? Bool(JsonValue v) => v.TryGetValue<bool>(out var b) ? b : null;
    private static IReadOnlyList<string> Strings(JsonNode? node) => (node as JsonArray ?? []).Select(Str).OfType<string>().ToArray();
    private static HashSet<(string, string)> Pairs(JsonNode? node) =>
        (node as JsonArray ?? []).Select(p => (RichText.Str(p, "left"), RichText.Str(p, "right"))).Where(p => p.Item1 is not null && p.Item2 is not null)
            .Select(p => (p.Item1!, p.Item2!)).ToHashSet();
    private static string Squash(string s) => new(s.Where(c => !char.IsWhiteSpace(c)).ToArray());

    /// <summary>The species and coefficients of a reaction, sides kept, order ignored: "2H2 + O2 -> 2H2O".</summary>
    private static string Species(string formula)
    {
        var sides = Squash(formula).Replace("<=>", "->").Replace("→", "->").Split("->");
        return string.Join("->", sides.Select(side => string.Join('+', side.Split('+').Where(x => x.Length > 0).OrderBy(x => x, StringComparer.Ordinal))));
    }
}
