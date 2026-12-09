using System.Text.Json;
using Ai.Domain;

namespace Ai.Application;

// ----- Verifiers (ADR-005 decision 9, A2): a second model checks what a first one wrote -----

/// <param name="Correct">The key the producer gave ("B", "true", a short answer); never shown to the solving model.</param>
public sealed record BlindQuestion(string Id, string Stem, IReadOnlyList<string>? Choices, string Correct);

/// <param name="ProducedOn">Where the questions were written; the solver prefers the other world.</param>
public sealed record BlindSolveRequest(IReadOnlyList<BlindQuestion>? Questions, ProviderHosting? ProducedOn);

public sealed record BlindAnswer(string Id, string? Answer, bool Matches, string? Reason);

public sealed record BlindSolveResponse(IReadOnlyList<BlindAnswer> Answers, IReadOnlyList<string> Mismatches, string Provider, string Model, ProviderHosting Hosting);

public sealed record GroundingSource(string Id, string Text);

public sealed record GroundingRequest(string? Answer, IReadOnlyList<GroundingSource>? Sources, ProviderHosting? ProducedOn);

public sealed record GroundingClaim(string Text, bool Supported, string? SourceId);

public sealed record GroundingResponse(IReadOnlyList<GroundingClaim> Claims, IReadOnlyList<string> Unsupported, string Provider, string Model, ProviderHosting Hosting);

public interface IAiVerifiers
{
    Task<BlindSolveResponse> BlindSolveAsync(string callerService, BlindSolveRequest request, string? traceId, CancellationToken cancellationToken);
    Task<GroundingResponse> GroundingAsync(string callerService, GroundingRequest request, string? traceId, CancellationToken cancellationToken);
}

/// <summary>
/// Both checks are ordinary uses of ai-service itself (their prompts and models are managed in the panel like any other);
/// any service may call them. Only D0 text: questions and source passages, never a student's own words.
/// </summary>
public sealed class AiVerifiers(IAiCompletions completions) : IAiVerifiers
{
    public const string BlindSolveUse = "ai.verify.blind-solve";
    public const string GroundingUse = "ai.verify.grounding";
    public const int MaxQuestions = 40;
    private static readonly JsonSerializerOptions Plain = new(JsonSerializerDefaults.Web) { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    public async Task<BlindSolveResponse> BlindSolveAsync(string callerService, BlindSolveRequest request, string? traceId, CancellationToken cancellationToken)
    {
        var questions = request.Questions ?? [];
        if (questions.Count is 0 or > MaxQuestions) throw AiProblem.Invalid("Ai.VerifyQuestions", $"1 ile {MaxQuestions} arasında soru gönderin.");
        if (questions.Any(question => string.IsNullOrWhiteSpace(question.Id) || string.IsNullOrWhiteSpace(question.Stem)) || questions.Select(question => question.Id).Distinct().Count() != questions.Count)
            throw AiProblem.Invalid("Ai.VerifyQuestions", "Her sorunun ayrı bir kimliği ve kökü olmalı.");
        // The key stays here: the model sees the stem and the choices only.
        var shown = questions.Select(question => new { id = question.Id, stem = question.Stem, choices = Lettered(question.Choices) });
        var answer = await completions.CompleteAsync(callerService, BlindSolveUse,
            new CompleteRequest(new Dictionary<string, string> { ["questions"] = JsonSerializer.Serialize(shown, Plain) }, null, null, DataClass.D0, null, null, null),
            traceId, cancellationToken, new CompletionOptions(AnyCaller: true, Avoid: request.ProducedOn));
        var solved = new Dictionary<string, (string? Answer, string? Reason)>();
        if (answer.Json is { ValueKind: JsonValueKind.Object } json && json.TryGetProperty("answers", out var list) && list.ValueKind == JsonValueKind.Array)
            foreach (var item in list.EnumerateArray().Where(item => item.ValueKind == JsonValueKind.Object))
                if (Text(item, "id") is { } id) solved[id] = (Text(item, "answer"), Text(item, "reason"));
        var answers = questions.Select(question =>
        {
            var found = solved.TryGetValue(question.Id, out var value) ? value : (Answer: null, Reason: "Model bu soruyu yanıtlamadı.");
            return new BlindAnswer(question.Id, found.Answer, Same(found.Answer, question.Correct), found.Reason);
        }).ToList();
        return new BlindSolveResponse(answers, answers.Where(item => !item.Matches).Select(item => item.Id).ToList(), answer.Provider, answer.Model, answer.Hosting);
    }

    public async Task<GroundingResponse> GroundingAsync(string callerService, GroundingRequest request, string? traceId, CancellationToken cancellationToken)
    {
        var sources = request.Sources ?? [];
        if (string.IsNullOrWhiteSpace(request.Answer)) throw AiProblem.Invalid("Ai.VerifyAnswer", "Denetlenecek yanıt gerekli.");
        if (sources.Count is 0 or > 30 || sources.Any(source => string.IsNullOrWhiteSpace(source.Id) || string.IsNullOrWhiteSpace(source.Text)))
            throw AiProblem.Invalid("Ai.VerifySources", "1 ile 30 arasında, kimliği ve metni olan kaynak gönderin.");
        var answer = await completions.CompleteAsync(callerService, GroundingUse,
            new CompleteRequest(new Dictionary<string, string>
            {
                ["answer"] = request.Answer.Trim(),
                ["sources"] = string.Join("\n\n", sources.Select(source => $"[{source.Id}]\n{source.Text.Trim()}"))
            }, null, null, DataClass.D0, null, null, null),
            traceId, cancellationToken, new CompletionOptions(AnyCaller: true, Avoid: request.ProducedOn));
        var known = sources.Select(source => source.Id).ToHashSet();
        var claims = new List<GroundingClaim>();
        if (answer.Json is { ValueKind: JsonValueKind.Object } json && json.TryGetProperty("claims", out var list) && list.ValueKind == JsonValueKind.Array)
            foreach (var item in list.EnumerateArray().Where(item => item.ValueKind == JsonValueKind.Object))
            {
                if (Text(item, "text") is not { Length: > 0 } text) continue;
                var source = Text(item, "sourceId");
                // "Supported" by a source that was never sent is not support.
                var supported = item.TryGetProperty("supported", out var flag) && flag.ValueKind == JsonValueKind.True && source is not null && known.Contains(source);
                claims.Add(new GroundingClaim(text, supported, supported ? source : null));
            }
        if (claims.Count == 0) throw new AiProblem("Ai.VerifyUnreadable", "Denetleyici model yanıtı cümlelere ayıramadı; yeniden deneyin.", 502);
        return new GroundingResponse(claims, claims.Where(claim => !claim.Supported).Select(claim => claim.Text).ToList(), answer.Provider, answer.Model, answer.Hosting);
    }

    private static List<string>? Lettered(IReadOnlyList<string>? choices) => choices?.Select((choice, index) => $"{(char)('A' + index)}) {choice}").ToList();

    private static string? Text(JsonElement item, string name) => item.TryGetProperty(name, out var value)
        ? value.ValueKind switch { JsonValueKind.String => value.GetString(), JsonValueKind.True => "true", JsonValueKind.False => "false", JsonValueKind.Number => value.GetRawText(), _ => null }
        : null;

    /// <summary>"b", "B)", " B " and "B" are the same choice; "Doğru"/"true" and numbers written differently too.</summary>
    internal static bool Same(string? given, string expected)
    {
        static string Norm(string value)
        {
            var text = value.Trim().TrimEnd(')', '.', ':').Trim().ToLower(System.Globalization.CultureInfo.GetCultureInfo("tr-TR"));
            return text switch { "doğru" or "true" or "evet" => "true", "yanlış" or "false" or "hayır" => "false", _ => text.Replace(',', '.') };
        }
        return given is not null && Norm(given) == Norm(expected);
    }
}
