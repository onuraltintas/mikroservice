using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Content.Application;
using EduPlatform.Shared.Kernel.Exceptions;

namespace Content.API;

/// <summary>
/// ADR-002 F5: question drafts from Claude (Anthropic Messages API). The curriculum place (lesson, topic, outcomes with their
/// names) goes into the prompt; the answer comes back as JSON and is checked against question/1. Nothing is saved here.
/// </summary>
public sealed class AnthropicQuestionDrafter(HttpClient http, AiOptions options, ICurriculumDirectory curriculum, ILogger<AnthropicQuestionDrafter> logger) : IQuestionDrafter
{
    public bool Enabled => !string.IsNullOrWhiteSpace(options.ApiKey);

    public async Task<QuestionDraftResult> DraftAsync(QuestionDraftRequest request, CancellationToken cancellationToken)
    {
        if (!Enabled) throw new BusinessRuleException("Ai.NotConfigured", "Yapay zekâ taslakları bu ortamda açık değil (Content:Ai:ApiKey).");
        if (!AiDraftParser.Types.Contains(request.Type)) throw new BusinessRuleException("Ai.Type", "Tür tek seçim, çoklu seçim, doğru-yanlış ya da kısa yanıt olmalı.");
        var count = Math.Clamp(request.Count, 1, 5);
        var ids = new List<Guid> { request.LessonId };
        if (request.TopicId is { } topic) ids.Add(topic);
        ids.AddRange(request.OutcomeIds ?? []);
        var nodes = await curriculum.ResolveAsync(ids, cancellationToken);
        string Name(Guid? id) => id is { } key && nodes.TryGetValue(key, out var node) ? (node.Code is { Length: > 0 } code ? $"{code} {node.Name}" : node.Path) : "";

        var place = new StringBuilder()
            .AppendLine($"Ders: {Name(request.LessonId)}")
            .AppendLine(request.TopicId is null ? "" : $"Konu: {Name(request.TopicId)}")
            .AppendLine(string.Join("\n", (request.OutcomeIds ?? []).Select(o => $"Kazanım: {Name(o)}")))
            .AppendLine(request.Grade is { } g ? $"Sınıf: {g}" : "")
            .AppendLine(request.Difficulty is { } d ? $"Zorluk (1 çok kolay – 5 çok zor): {d}" : "");
        var typeName = request.Type switch { "single" => "tek doğru cevaplı çoktan seçmeli (4 şık)", "multiple" => "birden çok doğru cevaplı çoktan seçmeli (4–5 şık)",
            "trueFalse" => "doğru-yanlış", _ => "kısa yanıtlı (kabul edilen yanıtların listesiyle)" };
        var prompt = $"""
            Türkiye'deki öğrenciler için {count} adet {typeName} soru taslağı yaz. Müfredattaki yeri:
            {place}
            {(string.IsNullOrWhiteSpace(request.Notes) ? "" : "Yazarın notları: " + request.Notes!.Trim())}
            Kurallar: Türkçe yaz; sorular yalnız verilen kazanımı ölçsün; çeldiriciler yaygın öğrenci yanılgılarından gelsin; tek bir doğru yanıt
            açıkça savunulabilir olsun; "hepsi/hiçbiri" şıkkı kullanma; formülleri $...$ içinde LaTeX ile yaz; her soruya kısa bir çözüm ekle.
            Yalnız şu biçimde JSON ver, başka metin yazma:
            {AiDraftParser.Format}
            """;
        using var message = new HttpRequestMessage(HttpMethod.Post, options.Endpoint)
        {
            Content = JsonContent.Create(new
            {
                model = options.Model, max_tokens = 4000,
                system = "Sen deneyimli bir ölçme-değerlendirme uzmanı ve soru yazarısın. Yazdıkların taslaktır; bir öğretmen inceleyecek.",
                messages = new[] { new { role = "user", content = prompt } }
            })
        };
        message.Headers.Add("x-api-key", options.ApiKey);
        message.Headers.Add("anthropic-version", "2023-06-01");
        using var response = await http.SendAsync(message, cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            logger.LogWarning("AI draft request failed: {Status} {Body}", (int)response.StatusCode, await response.Content.ReadAsStringAsync(cancellationToken));
            throw new BusinessRuleException("Ai.Failed", "Yapay zekâ servisi şu an yanıt vermedi; biraz sonra yeniden deneyin.");
        }
        var json = await response.Content.ReadFromJsonAsync<JsonObject>(cancellationToken);
        var text = string.Concat((json?["content"] as JsonArray ?? []).Where(c => c?["type"]?.GetValue<string>() == "text").Select(c => c!["text"]!.GetValue<string>()));
        var drafts = AiDraftParser.Parse(text, request.Type);
        if (drafts.Count == 0) throw new BusinessRuleException("Ai.Unreadable", "Yapay zekânın yanıtı okunamadı; yeniden deneyin.");
        return new QuestionDraftResult(json?["model"]?.GetValue<string>() ?? options.Model, drafts);
    }
}
