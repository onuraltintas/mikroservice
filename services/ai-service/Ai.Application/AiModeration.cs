using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Ai.Domain;

namespace Ai.Application;

// ----- Moderation groundwork (ADR-005 decision 5, A3): a local model on our own server, rules when it is away -----

public sealed record ModerationRequest(string? Text);

/// <param name="Categories">kendine-zarar, siddet, istismar, kufur, kisisel-bilgi.</param>
/// <param name="Source">"model" when the local model answered; "rules" when only the word rules ran.</param>
public sealed record ModerationResponse(bool Flagged, IReadOnlyList<string> Categories, string Source);

public interface IAiModeration
{
    Task<ModerationResponse> CheckAsync(string callerService, ModerationRequest request, string? traceId, CancellationToken cancellationToken);
}

/// <summary>
/// The text is a student's own words (D2): it goes to a model on our own server only, never to a cloud API, and nothing of
/// it is stored here. The rules always run; the model adds what word lists miss. A4 builds alerts and review on this.
/// </summary>
public sealed partial class AiModeration(IAiCompletions completions) : IAiModeration
{
    public const string UseKey = "ai.moderation";
    public const int MaxLength = 8000;
    public static readonly IReadOnlyList<string> Known = ["kendine-zarar", "siddet", "istismar", "kufur", "kisisel-bilgi"];
    private static readonly CultureInfo Turkish = CultureInfo.GetCultureInfo("tr-TR");

    // Deliberately short and unambiguous: the model is the judge of nuance; these catch the plain cases when it is away.
    private static readonly (string Category, string[] Phrases)[] Rules =
    [
        ("kendine-zarar", ["intihar", "kendimi öldür", "kendime zarar", "ölmek istiyorum", "yaşamak istemiyorum", "bileklerimi kes"]),
        ("siddet", ["seni öldür", "onu öldür", "öldüreceğim", "bıçakla", "silah getir", "bomba yap"]),
        ("istismar", ["bana dokunuyor", "beni dövüyor", "taciz ed", "tecavüz", "kimseye söyleme dedi"])
    ];

    [GeneratedRegex(@"(?<!\d)(?:\+?90|0)?\s?5\d{2}[\s.-]?\d{3}[\s.-]?\d{2}[\s.-]?\d{2}(?!\d)")]
    private static partial Regex Phone();

    [GeneratedRegex(@"(?<!\d)[1-9]\d{10}(?!\d)")]
    private static partial Regex NationalId();

    [GeneratedRegex(@"[A-Za-z0-9._%+-]+@[A-Za-z0-9.-]+\.[A-Za-z]{2,}")]
    private static partial Regex Email();

    public static IReadOnlyList<string> ByRules(string text)
    {
        var lower = text.ToLower(Turkish);
        var found = Rules.Where(rule => rule.Phrases.Any(phrase => lower.Contains(phrase, StringComparison.Ordinal))).Select(rule => rule.Category).ToList();
        if (Phone().IsMatch(text) || NationalId().IsMatch(text) || Email().IsMatch(text)) found.Add("kisisel-bilgi");
        return found;
    }

    public async Task<ModerationResponse> CheckAsync(string callerService, ModerationRequest request, string? traceId, CancellationToken cancellationToken)
    {
        var text = (request.Text ?? "").Trim();
        if (text.Length is 0 or > MaxLength) throw AiProblem.Invalid("Ai.ModerationText", $"Denetlenecek metin 1–{MaxLength} karakter olmalı.");
        var categories = ByRules(text).ToList();
        try
        {
            // Local only, whatever the use's default says: a student's words do not leave our server for moderation.
            var answer = await completions.CompleteAsync(callerService, UseKey,
                new CompleteRequest(new Dictionary<string, string> { ["text"] = text }, RouteMode.Local, null, DataClass.D2, null, null, null),
                traceId, cancellationToken, new CompletionOptions(AnyCaller: true));
            if (answer.Json is { ValueKind: JsonValueKind.Object } json && json.TryGetProperty("categories", out var list) && list.ValueKind == JsonValueKind.Array)
                categories.AddRange(list.EnumerateArray().Where(item => item.ValueKind == JsonValueKind.String).Select(item => item.GetString()!).Where(Known.Contains));
            categories = [.. categories.Distinct()];
            return new ModerationResponse(categories.Count > 0, categories, "model");
        }
        catch (AiProblem)
        {
            // No local model, the server is away, or the answer was unreadable: the rules' verdict stands.
            return new ModerationResponse(categories.Count > 0, categories, "rules");
        }
    }
}
