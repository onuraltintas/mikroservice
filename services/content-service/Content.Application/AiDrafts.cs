using System.Text.Json;
using System.Text.Json.Nodes;
using Content.Domain.Bodies;

namespace Content.Application;

/// <param name="Type">single, multiple, trueFalse or shortText.</param>
/// <param name="Route">ADR-005 decision 6: "Local" (our own server), "Api" (a cloud model) or "Auto"; left out, the panel's setting for this job decides.</param>
public sealed record QuestionDraftRequest(Guid LessonId, Guid? TopicId, IReadOnlyList<Guid>? OutcomeIds, string Type, int Count, int? Difficulty, int? Grade, string? Notes,
    string? Route = null);

/// <param name="Seconds">Null when this job has not run on that model yet.</param>
/// <param name="Hosting">"SelfHosted" or "Cloud": where the drafts would be written.</param>
public sealed record QuestionDraftEstimate(int QueueAhead, int? Seconds, decimal? Cost, string? Model, string? Hosting);

/// <summary>A drafted question body (question/1), not saved: the author reads it, edits it and saves it as a draft that still goes through review.</summary>
public sealed record QuestionDraft(string Title, JsonElement Body, IReadOnlyList<string> Issues);

/// <param name="Hosting">"SelfHosted" or "Cloud": where the drafts were written.</param>
public sealed record QuestionDraftResult(string Model, IReadOnlyList<QuestionDraft> Drafts, string? Hosting = null, decimal? Cost = null);

/// <summary>ADR-002 F5 (decision 07.12.2026): AI writes drafts only; a person checks, edits and sends them to review.</summary>
public interface IQuestionDrafter
{
    bool Enabled { get; }
    Task<QuestionDraftResult> DraftAsync(QuestionDraftRequest request, CancellationToken cancellationToken);
    /// <summary>How long and how much a draft would take on the chosen route, before the author asks for it.</summary>
    Task<QuestionDraftEstimate> EstimateAsync(string? route, CancellationToken cancellationToken);
}

/// <summary>The model's answer, as JSON, turned into question/1 bodies; anything malformed is reported, not guessed.</summary>
public static class AiDraftParser
{
    public static readonly string[] Types = ["single", "multiple", "trueFalse", "shortText"];

    /// <summary>The format the model is asked for.</summary>
    public const string Format = """
        {"questions":[{"title":"kısa başlık","stem":"soru kökü (paragraflar \n ile; formül $...$ LaTeX)","choices":["A şıkkı","B şıkkı","C şıkkı","D şıkkı"],
          "correct":"B" | ["A","C"] | true | ["kabul edilen yanıt", "…"],"solution":"çözüm açıklaması"}]}
        """;

    public static IReadOnlyList<QuestionDraft> Parse(string modelText, string type)
    {
        var start = modelText.IndexOf('{'); var end = modelText.LastIndexOf('}');
        if (start < 0 || end <= start) return [];
        JsonNode? root;
        try { root = JsonNode.Parse(modelText[start..(end + 1)]); } catch (JsonException) { return []; }
        var drafts = new List<QuestionDraft>();
        foreach (var q in (root?["questions"] as JsonArray ?? []).OfType<JsonObject>().Take(10))
        {
            var issues = new List<string>();
            var title = (RichText.Str(q, "title") ?? "Yapay zekâ taslağı").Trim();
            JsonObject? interaction = null;
            var letters = "ABCDE";
            switch (type)
            {
                case "single": case "multiple":
                {
                    var choices = (q["choices"] as JsonArray ?? []).Select(c => (c as JsonValue)?.TryGetValue<string>(out var s) == true ? s.Trim() : null).Where(s => !string.IsNullOrEmpty(s)).Take(5).ToList();
                    if (choices.Count < 2) { issues.Add("Şık sayısı yetersiz."); break; }
                    var list = new JsonArray(choices.Select((c, i) => (JsonNode)new JsonObject { ["id"] = letters[i].ToString(), ["content"] = Doc(c!) }).ToArray());
                    var correct = q["correct"] switch
                    {
                        JsonArray a => a.Select(x => x?.ToString().Trim().ToUpperInvariant()).OfType<string>().ToArray(),
                        JsonValue v => [v.ToString().Trim().ToUpperInvariant()],
                        _ => []
                    };
                    correct = correct.Where(c => c.Length == 1 && letters[..choices.Count].Contains(c[0])).Distinct().ToArray();
                    if (correct.Length == 0) issues.Add("Doğru şık belirtilmemiş.");
                    interaction = type == "single"
                        ? new JsonObject { ["type"] = "single", ["choices"] = list, ["correct"] = correct.FirstOrDefault() }
                        : new JsonObject { ["type"] = "multiple", ["choices"] = list, ["correct"] = new JsonArray(correct.Select(c => (JsonNode)c).ToArray()), ["scoring"] = "allOrNothing" };
                    if (type == "single" && correct.Length > 1) issues.Add("Tek doğru istenmişti; birden çok doğru verildi, ilki alındı.");
                    break;
                }
                case "trueFalse":
                    interaction = new JsonObject { ["type"] = "trueFalse", ["correct"] = q["correct"] is JsonValue b && b.TryGetValue<bool>(out var value) ? value : null };
                    if (interaction["correct"] is null) issues.Add("Doğru/yanlış belirtilmemiş.");
                    break;
                default:
                    var accepted = q["correct"] switch
                    {
                        JsonArray a => a.Select(x => x?.ToString().Trim()).Where(x => !string.IsNullOrEmpty(x)).ToArray(),
                        JsonValue v => [v.ToString().Trim()],
                        _ => []
                    };
                    interaction = new JsonObject { ["type"] = "shortText", ["accepted"] = new JsonArray(accepted.Select(a => (JsonNode)a!).ToArray()) };
                    break;
            }
            if (interaction is null) { drafts.Add(new QuestionDraft(title, JsonSerializer.SerializeToElement(new JsonObject()), issues)); continue; }
            var body = new JsonObject
            {
                ["stem"] = Doc(RichText.Str(q, "stem") ?? ""),
                ["parts"] = new JsonArray(new JsonObject { ["id"] = "a", ["points"] = 1, ["interaction"] = interaction })
            };
            if (RichText.Str(q, "solution") is { Length: > 0 } solution) body["solution"] = Doc(solution);
            issues.AddRange(QuestionBody.Check(body).Items.Select(i => i.Message));
            drafts.Add(new QuestionDraft(title.Length > 200 ? title[..200] : title, JsonSerializer.SerializeToElement(body), issues));
        }
        return drafts;
    }

    /// <summary>Text with $…$ formulas as paragraphs with inline math nodes.</summary>
    public static JsonObject Doc(string text)
    {
        var paragraphs = new JsonArray();
        foreach (var line in text.Replace("\r", "").Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0))
        {
            var content = new JsonArray();
            var parts = line.Split('$');
            for (var i = 0; i < parts.Length; i++)
            {
                if (parts[i].Length == 0) continue;
                content.Add(i % 2 == 1 && i < parts.Length - 1
                    ? new JsonObject { ["type"] = "inlineMath", ["attrs"] = new JsonObject { ["latex"] = parts[i] } }
                    : new JsonObject { ["type"] = "text", ["text"] = i % 2 == 1 ? "$" + parts[i] : parts[i] });
            }
            paragraphs.Add(new JsonObject { ["type"] = "paragraph", ["content"] = content });
        }
        return new JsonObject { ["type"] = "doc", ["content"] = paragraphs };
    }
}
