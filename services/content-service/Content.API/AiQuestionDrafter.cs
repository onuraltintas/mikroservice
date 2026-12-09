using System.Text;
using Content.Application;
using EduPlatform.Shared.Ai;
using EduPlatform.Shared.Kernel.Exceptions;

namespace Content.API;

/// <summary>
/// ADR-002 F5, moved by ADR-005 (09.12.2026): question drafts come from ai-service, the one door to every model. This
/// service names its use (<see cref="UseKey"/>) and sends the curriculum place; the prompt, the model, the route (our
/// GPU or a cloud API), the budget and the usage record all live in ai-service and are managed in the panel.
/// The answer is still checked against question/1 here, and nothing is saved.
/// </summary>
public sealed class AiQuestionDrafter(IAiClient ai, ICurriculumDirectory curriculum, ILogger<AiQuestionDrafter> logger) : IQuestionDrafter
{
    public const string UseKey = "content.question-draft";

    /// <summary>What <see cref="AiDraftParser"/> reads; ai-service keeps these in every prompt version's answer.</summary>
    public static readonly string[] RequiredPaths = ["questions", "questions[].stem"];

    private static int _declared;

    public bool Enabled => ai.Enabled;

    public async Task<QuestionDraftResult> DraftAsync(QuestionDraftRequest request, CancellationToken cancellationToken)
    {
        if (!Enabled) throw new BusinessRuleException("Ai.NotConfigured", "Yapay zekâ taslakları bu ortamda açık değil (yapay zekâ servisi bağlı değil).");
        if (!AiDraftParser.Types.Contains(request.Type)) throw new BusinessRuleException("Ai.Type", "Tür tek seçim, çoklu seçim, doğru-yanlış ya da kısa yanıt olmalı.");
        var count = Math.Clamp(request.Count, 1, 5);
        var ids = new List<Guid> { request.LessonId };
        if (request.TopicId is { } topic) ids.Add(topic);
        ids.AddRange(request.OutcomeIds ?? []);
        var nodes = await curriculum.ResolveAsync(ids, cancellationToken);
        string Name(Guid? id) => id is { } key && nodes.TryGetValue(key, out var node) ? (node.Code is { Length: > 0 } code ? $"{code} {node.Name}" : node.Path) : "";

        var place = new StringBuilder().AppendLine($"Ders: {Name(request.LessonId)}");
        if (request.TopicId is not null) place.AppendLine($"Konu: {Name(request.TopicId)}");
        foreach (var outcome in request.OutcomeIds ?? []) place.AppendLine($"Kazanım: {Name(outcome)}");
        if (request.Grade is { } grade) place.AppendLine($"Sınıf: {grade}");
        if (request.Difficulty is { } difficulty) place.AppendLine($"Zorluk (1 çok kolay – 5 çok zor): {difficulty}");
        var typeName = request.Type switch { "single" => "tek doğru cevaplı çoktan seçmeli (4 şık)", "multiple" => "birden çok doğru cevaplı çoktan seçmeli (4–5 şık)",
            "trueFalse" => "doğru-yanlış", _ => "kısa yanıtlı (kabul edilen yanıtların listesiyle)" };

        var route = RouteOf(request.Route);
        await DeclareContractOnceAsync(cancellationToken);
        AiResponse response;
        try
        {
            // D0: curriculum names and the author's notes only; no student data.
            response = await ai.CompleteAsync(UseKey, new AiRequest(new Dictionary<string, string>
            {
                ["count"] = count.ToString(),
                ["type_name"] = typeName,
                ["place"] = place.ToString().TrimEnd(),
                ["notes"] = string.IsNullOrWhiteSpace(request.Notes) ? "" : "Yazarın notları: " + request.Notes.Trim(),
                ["format"] = AiDraftParser.Format
            }, route), cancellationToken);
        }
        catch (AiClientException error)
        {
            logger.LogWarning("AI draft request failed: {Code} {Status}", error.Code, error.Status);
            // ai-service's own message says what the person can do (budget spent, no model, GPU busy).
            throw new BusinessRuleException(error.Code, error.Status >= 500 ? "Yapay zekâ servisi şu an yanıt vermedi; biraz sonra yeniden deneyin." : error.Message);
        }
        var drafts = AiDraftParser.Parse(response.Text, request.Type);
        if (drafts.Count == 0) throw new BusinessRuleException("Ai.Unreadable", "Yapay zekânın yanıtı okunamadı; yeniden deneyin.");
        return new QuestionDraftResult(response.Model, drafts, response.Hosting, response.Cost);
    }

    public async Task<QuestionDraftEstimate> EstimateAsync(string? route, CancellationToken cancellationToken)
    {
        if (!Enabled) throw new BusinessRuleException("Ai.NotConfigured", "Yapay zekâ taslakları bu ortamda açık değil (yapay zekâ servisi bağlı değil).");
        try
        {
            var estimate = await ai.EstimateAsync(UseKey, new AiRequest(new Dictionary<string, string>(), RouteOf(route)), cancellationToken);
            return new QuestionDraftEstimate(estimate.QueueAhead, estimate.Seconds, estimate.Cost, estimate.Model, estimate.Hosting);
        }
        catch (AiClientException error)
        {
            // The refusal is the answer: "the budget is spent", "our server has no model for this job".
            throw new BusinessRuleException(error.Code, error.Status >= 500 ? "Yapay zekâ servisi şu an yanıt vermedi; biraz sonra yeniden deneyin." : error.Message);
        }
    }

    private static AiRoute? RouteOf(string? route) => string.IsNullOrWhiteSpace(route) ? null
        : Enum.TryParse<AiRoute>(route, ignoreCase: true, out var value) && Enum.IsDefined(value) ? value
        : throw new BusinessRuleException("Ai.Route", "Çalışma yeri Local, Api ya da Auto olmalı.");

    /// <summary>Once per process, and never in the way of a draft: the seed already carries the same paths.</summary>
    private async Task DeclareContractOnceAsync(CancellationToken cancellationToken)
    {
        if (Interlocked.Exchange(ref _declared, 1) == 1) return;
        try
        {
            await ai.DeclareContractAsync(UseKey, RequiredPaths, cancellationToken);
        }
        catch (AiClientException error)
        {
            Interlocked.Exchange(ref _declared, 0);
            logger.LogWarning("The output contract of {Use} could not be declared: {Code}", UseKey, error.Code);
        }
    }
}
