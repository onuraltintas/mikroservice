using System.Text.Json.Nodes;

namespace Content.Domain.Bodies;

/// <summary>
/// ADR-002 F2: the body of a test or mock exam, schema 1 (<c>assessment/1</c>):
/// <code>
/// { "kind": "test" | "mockExam", "templateId": guid?, "instructions": doc?, "timeLimitMinutes": int?,
///   "settings": { "wrongPenalty": 0–1, "shuffleItems": bool, "shuffleChoices": bool, "showResults": "immediately" | "afterClose" | "never" },
///   "sections": [ { "id", "title", "lessonId": guid?, "timeLimitMinutes": int?,
///                   "items": [ { "contentId": guid, "versionNo": int, "points": number? } ] } ] }
/// </code>
/// Items are published question versions (<c>contentId@version</c>); whether each exists and is published is checked when the
/// form goes to review, not on every save.
/// </summary>
public static class AssessmentBody
{
    public const int SchemaVersion = 1;
    public const int MaxSections = 20;
    public const int MaxItems = 300;

    public static BodyIssueList Check(JsonNode? body)
    {
        var issues = new BodyIssueList();
        if (body is not JsonObject root)
        {
            issues.Structure("$", "Assessment.NotObject", "Test gövdesi bir nesne olmalıdır.");
            return issues;
        }
        if (RichText.Str(root, "kind") is not ("test" or "mockExam"))
            issues.Structure("$.kind", "Assessment.Kind", "Tür test ya da deneme (test, mockExam) olmalıdır.");
        if (root["templateId"] is not null && !Guid.TryParse(RichText.Str(root, "templateId"), out _))
            issues.Structure("$.templateId", "Assessment.Template", "Şablon kimliği geçersiz.");
        if (root["instructions"] is not null) RichText.Check(root["instructions"], "$.instructions", issues);
        Minutes(root, "timeLimitMinutes", "$.timeLimitMinutes", issues);
        Settings(root["settings"], issues);

        if (root["sections"] is not JsonArray sections)
        {
            issues.Structure("$.sections", "Assessment.SectionsMissing", "Testin bölümleri bir liste olmalıdır.");
            return issues;
        }
        if (sections.Count == 0) issues.Incomplete("$.sections", "Assessment.NoSections", "Teste en az bir bölüm ekleyin.");
        if (sections.Count > MaxSections) issues.Structure("$.sections", "Assessment.TooManySections", $"En çok {MaxSections} bölüm olabilir.");
        var ids = new HashSet<string>(StringComparer.Ordinal);
        var items = new HashSet<Guid>();
        var total = 0;
        for (var i = 0; i < sections.Count; i++)
        {
            var path = $"$.sections[{i}]";
            if (sections[i] is not JsonObject section)
            {
                issues.Structure(path, "Assessment.SectionInvalid", "Her bölüm bir nesne olmalıdır.");
                continue;
            }
            var id = RichText.Str(section, "id");
            if (!Ids.IsValid(id)) issues.Structure(path + ".id", "Assessment.SectionId", Ids.Rule);
            else if (!ids.Add(id!)) issues.Structure(path + ".id", "Assessment.SectionIdTaken", "Bölüm kimlikleri benzersiz olmalıdır.");
            if (string.IsNullOrWhiteSpace(RichText.Str(section, "title")) || RichText.Str(section, "title")!.Length > 80)
                issues.Incomplete(path + ".title", "Assessment.SectionTitle", "Bölüm adı 1–80 karakter olmalıdır.");
            if (section["lessonId"] is not null && !Guid.TryParse(RichText.Str(section, "lessonId"), out _))
                issues.Structure(path + ".lessonId", "Assessment.SectionLesson", "Bölümün ders kimliği geçersiz.");
            Minutes(section, "timeLimitMinutes", path + ".timeLimitMinutes", issues);
            if (section["items"] is not JsonArray list)
            {
                issues.Structure(path + ".items", "Assessment.ItemsMissing", "Bölümün soruları bir liste olmalıdır.");
                continue;
            }
            if (list.Count == 0) issues.Incomplete(path + ".items", "Assessment.SectionEmpty", "Bölüme en az bir soru ekleyin.");
            total += list.Count;
            for (var j = 0; j < list.Count; j++)
            {
                var at = $"{path}.items[{j}]";
                if (!Guid.TryParse(RichText.Str(list[j], "contentId"), out var contentId) || contentId == Guid.Empty
                    || RichText.Int(list[j]?["versionNo"]) is not (>= 1))
                {
                    issues.Structure(at, "Assessment.ItemRef", "Her soru bir içerik kimliği ve sürüm numarası (contentId, versionNo) olmalıdır.");
                    continue;
                }
                if (!items.Add(contentId)) issues.Structure(at, "Assessment.ItemRepeated", "Aynı soru testte iki kez var.");
                if (list[j]?["points"] is not null && QuestionBody.Num(list[j]?["points"]) is not (> 0 and <= 100))
                    issues.Structure(at + ".points", "Assessment.ItemPoints", "Soru puanı 0'dan büyük, en çok 100 olmalıdır.");
            }
        }
        if (total > MaxItems) issues.Structure("$.sections", "Assessment.TooManyItems", $"Bir testte en çok {MaxItems} soru olabilir.");
        return issues;
    }

    /// <summary>The (contentId, versionNo) pairs a form body points at, in order.</summary>
    public static IReadOnlyList<(Guid ContentId, int VersionNo)> Items(JsonNode? body) =>
        (body?["sections"] as JsonArray ?? [])
            .SelectMany(section => section?["items"] as JsonArray ?? [])
            .Select(item => (Guid.TryParse(RichText.Str(item, "contentId"), out var id) ? id : Guid.Empty, RichText.Int(item?["versionNo"]) ?? 0))
            .Where(item => item.Item1 != Guid.Empty && item.Item2 >= 1)
            .ToArray();

    private static void Settings(JsonNode? node, BodyIssueList issues)
    {
        if (node is null) return;
        if (node is not JsonObject settings)
        {
            issues.Structure("$.settings", "Assessment.Settings", "Ayarlar bir nesne olmalıdır.");
            return;
        }
        if (settings["wrongPenalty"] is not null && QuestionBody.Num(settings["wrongPenalty"]) is not (>= 0 and <= 1))
            issues.Structure("$.settings.wrongPenalty", "Assessment.Penalty", "Yanlış cezası 0 ile 1 arasında olmalıdır.");
        foreach (var flag in new[] { "shuffleItems", "shuffleChoices" })
            if (settings[flag] is { } value && value.GetValueKind() is not (System.Text.Json.JsonValueKind.True or System.Text.Json.JsonValueKind.False))
                issues.Structure("$.settings." + flag, "Assessment.Flag", "Açık ya da kapalı (true/false) olmalıdır.");
        if (settings["showResults"] is not null && RichText.Str(settings, "showResults") is not ("immediately" or "afterClose" or "never"))
            issues.Structure("$.settings.showResults", "Assessment.ShowResults", "Sonuç gösterimi immediately, afterClose ya da never olmalıdır.");
    }

    private static void Minutes(JsonObject node, string field, string path, BodyIssueList issues)
    {
        if (node[field] is not null && RichText.Int(node[field]) is not (>= 1 and <= 600))
            issues.Structure(path, "Assessment.Minutes", "Süre 1–600 dakika olmalıdır.");
    }
}
