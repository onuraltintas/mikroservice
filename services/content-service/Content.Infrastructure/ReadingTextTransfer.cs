using System.Text.Json;
using System.Text.Json.Nodes;
using Content.Application;
using Content.Domain;
using Content.Domain.Bodies;
using EduPlatform.Shared.Kernel.Exceptions;
using Microsoft.EntityFrameworkCore;

namespace Content.Infrastructure;

public sealed class ReadingTextTransfer(ContentDbContext db, TimeProvider clock) : IReadingTextTransfer
{
    public const string LibraryCode = "hizli-okuma";
    public const int MaxTexts = 2000;
    public const string Note = "Hızlı Okuma'dan aktarıldı (canlıda incelenmiş içerik).";

    public async Task<ReadingTransferResult> TransferAsync(ReadingTransferRequest request, Guid by, CancellationToken ct)
    {
        if (request.Texts is not { Count: > 0 } || request.Texts.Count > MaxTexts)
            throw new BusinessRuleException("Content.TransferSize", $"1–{MaxTexts} metin gönderilmelidir.");
        var now = clock.GetUtcNow().UtcDateTime;
        var library = await db.Libraries.FirstOrDefaultAsync(l => l.Code == LibraryCode, ct);
        if (library is null)
        {
            library = ContentLibrary.CreatePlatform(LibraryCode, "Hızlı Okuma", now);
            db.Libraries.Add(library);
            await db.SaveChangesAsync(ct);
        }

        var origins = request.Texts.Select(t => t.Id).Concat((request.Questions ?? []).Select(q => q.Id)).ToArray();
        var existing = await db.Items.AsNoTracking().Where(i => i.OriginContentId != null && origins.Contains(i.OriginContentId.Value))
            .Select(i => new { Origin = i.OriginContentId!.Value, i.Id, i.PublishedVersionNo }).ToDictionaryAsync(i => i.Origin, ct);
        var problems = new List<string>();
        int texts = 0, questions = 0, already = 0;
        var stimulusOf = existing.ToDictionary(e => e.Key, e => (e.Value.Id, e.Value.PublishedVersionNo ?? 1));
        var byText = (request.Questions ?? []).GroupBy(q => q.ReadingTextId).ToDictionary(g => g.Key, g => g.OrderBy(q => q.OrderIndex ?? 0).ToList());

        foreach (var text in request.Texts)
        {
            if (existing.ContainsKey(text.Id)) { already++; }
            else
            {
                try
                {
                    var body = new JsonObject
                    {
                        ["content"] = Paragraphs(text.Content), ["lineNumbers"] = false,
                        ["speedReading"] = new JsonObject
                        {
                            ["category"] = text.Category, ["difficultyLevel"] = text.DifficultyLevel, ["language"] = text.Language ?? "tr", ["tags"] = text.Tags,
                            ["wordCount"] = text.WordCount, ["recommendedMinLevel"] = text.RecommendedMinLevel, ["recommendedMaxLevel"] = text.RecommendedMaxLevel,
                            ["targetAgeGroupId"] = text.TargetAgeGroupId?.ToString()
                        }
                    };
                    var classification = ContentClassification.Empty with
                    {
                        Difficulty = text.DifficultyLevel is >= 1 and <= 5 ? text.DifficultyLevel : null,
                        Keywords = new[] { text.Category }.OfType<string>().Where(k => k.Length is > 0 and <= ContentClassification.MaxKeywordLength).ToArray()
                    };
                    var item = ContentItem.ImportPublished(library.Id, ContentType.Stimulus, text.Title, 1, body.ToJsonString(), by, now,
                        classification.Normalize(), text.Id, Note);
                    db.Items.Add(item);
                    stimulusOf[text.Id] = (item.Id, 1);
                    texts++;
                }
                catch (BusinessRuleException e) { problems.Add($"Metin {text.Id} ({text.Title}): {e.Message}"); continue; }
            }

            if (!byText.TryGetValue(text.Id, out var list) || !stimulusOf.TryGetValue(text.Id, out var stimulus)) continue;
            var number = 0;
            foreach (var q in list)
            {
                number++;
                if (existing.ContainsKey(q.Id)) { already++; continue; }
                try
                {
                    var correct = (q.CorrectAnswer ?? "").Trim().ToUpperInvariant();
                    var choices = new[] { ("A", q.OptionA), ("B", q.OptionB), ("C", q.OptionC), ("D", q.OptionD) }.Where(c => !string.IsNullOrWhiteSpace(c.Item2)).ToArray();
                    var body = new JsonObject
                    {
                        ["stem"] = Paragraphs(q.QuestionText),
                        ["stimulus"] = new JsonObject { ["contentId"] = stimulus.Item1.ToString(), ["versionNo"] = stimulus.Item2 },
                        ["parts"] = new JsonArray(new JsonObject
                        {
                            ["id"] = "a", ["points"] = 1,
                            ["interaction"] = new JsonObject
                            {
                                ["type"] = "single", ["correct"] = correct,
                                ["choices"] = new JsonArray(choices.Select(c => (JsonNode)new JsonObject { ["id"] = c.Item1, ["content"] = Paragraphs(c.Item2) }).ToArray())
                            }
                        })
                    };
                    if (!string.IsNullOrWhiteSpace(q.Explanation)) body["solution"] = Paragraphs(q.Explanation);
                    var classification = ContentClassification.Empty with
                    {
                        Difficulty = q.DifficultyLevel is >= 1 and <= 5 ? q.DifficultyLevel : null,
                        Bloom = q.BloomLevel is >= 1 and <= 6 ? (BloomLevel)(q.BloomLevel.Value - 1) : null,
                        Purpose = QuestionPurpose.Practice
                    };
                    db.Items.Add(ContentItem.ImportPublished(library.Id, ContentType.Question, $"{Short(text.Title)} · soru {number}", QuestionBody.SchemaVersion,
                        body.ToJsonString(), by, now, classification.Normalize(), q.Id, Note));
                    questions++;
                }
                catch (BusinessRuleException e) { problems.Add($"Soru {q.Id}: {e.Message}"); }
            }
            if ((texts + questions) % 200 == 0) await db.SaveChangesAsync(ct);
        }
        foreach (var orphan in (request.Questions ?? []).Where(q => request.Texts.All(t => t.Id != q.ReadingTextId)).Take(20))
            problems.Add($"Soru {orphan.Id}: metni ({orphan.ReadingTextId}) bu dosyada yok.");
        await db.SaveChangesAsync(ct);
        return new ReadingTransferResult(library.Id, texts, questions, already, problems);
    }

    private static string Short(string title) => title.Length > 150 ? title[..150] : title;

    /// <summary>Paragraphs from blank lines; single line breaks inside a paragraph stay as breaks.</summary>
    private static JsonObject Paragraphs(string text)
    {
        var paragraphs = new JsonArray();
        foreach (var block in text.Replace("\r", "").Split("\n\n", StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var content = new JsonArray();
            var lines = block.Split('\n');
            for (var i = 0; i < lines.Length; i++)
            {
                if (i > 0) content.Add(new JsonObject { ["type"] = "hardBreak" });
                if (lines[i].Trim().Length > 0) content.Add(new JsonObject { ["type"] = "text", ["text"] = lines[i].Trim() });
            }
            paragraphs.Add(new JsonObject { ["type"] = "paragraph", ["content"] = content });
        }
        return new JsonObject { ["type"] = "doc", ["content"] = paragraphs };
    }
}
