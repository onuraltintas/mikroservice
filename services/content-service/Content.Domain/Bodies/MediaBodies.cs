using System.Text.Json.Nodes;

namespace Content.Domain.Bodies;

/// <summary>
/// ADR-002 F3 (09.12.2026): the bodies of media and lesson pages, schema 1.
/// <code>
/// video/1:    { "assetId", "poster": {"assetId","alt"}?, "captions": [{"lang","label","assetId"}]?, "chapters": [{"at","title"}]?,
///               "description": doc?, "transcript": doc? }
/// audio/1:    { "assetId", "chapters": [...]?, "description": doc?, "transcript": doc? }
/// document/1: { "assetId", "description": doc? }
/// lesson/1:   { "objectives": doc?, "blocks": [ {"id","type":"text","content": doc} | {"id","type":"content","contentId","versionNo"} ] }
/// </code>
/// Whether the files are of the right kind (and a video's HLS is ready) and the lesson's content is published is checked when
/// the item goes to review.
/// </summary>
public static class MediaBodies
{
    public const int MaxChapters = 100;
    public const int MaxCaptions = 10;
    public const int MaxBlocks = 100;

    public static BodyIssueList Video(JsonNode? body) => Media(body, "Video", video: true);
    public static BodyIssueList Audio(JsonNode? body) => Media(body, "Audio", video: false);

    public static BodyIssueList Document(JsonNode? body)
    {
        var issues = new BodyIssueList();
        if (body is not JsonObject root) { issues.Structure("$", "Document.NotObject", "Belge gövdesi bir nesne olmalıdır."); return issues; }
        Asset(root, "$", "PDF dosyası yüklenmemiş.", "Document", issues);
        Doc(root, "description", issues);
        return issues;
    }

    public static BodyIssueList Lesson(JsonNode? body)
    {
        var issues = new BodyIssueList();
        if (body is not JsonObject root) { issues.Structure("$", "Lesson.NotObject", "Ders sayfası gövdesi bir nesne olmalıdır."); return issues; }
        Doc(root, "objectives", issues);
        if (root["blocks"] is not JsonArray blocks) { issues.Structure("$.blocks", "Lesson.BlocksMissing", "Ders sayfasının blokları bir liste olmalıdır."); return issues; }
        if (blocks.Count == 0) issues.Incomplete("$.blocks", "Lesson.Empty", "Ders sayfasına en az bir blok ekleyin.");
        if (blocks.Count > MaxBlocks) issues.Structure("$.blocks", "Lesson.TooManyBlocks", $"En çok {MaxBlocks} blok olabilir.");
        var ids = new HashSet<string>(StringComparer.Ordinal);
        for (var i = 0; i < blocks.Count; i++)
        {
            var at = $"$.blocks[{i}]";
            var id = RichText.Str(blocks[i], "id");
            if (!Ids.IsValid(id)) issues.Structure(at + ".id", "Lesson.BlockId", Ids.Rule);
            else if (!ids.Add(id!)) issues.Structure(at + ".id", "Lesson.BlockIdTaken", "Blok kimlikleri benzersiz olmalıdır.");
            switch (RichText.Str(blocks[i], "type"))
            {
                case "text":
                    RichText.Check(blocks[i]!["content"], at + ".content", issues);
                    if (blocks[i]!["content"] is JsonObject && RichText.IsEmpty(blocks[i]!["content"])) issues.Incomplete(at + ".content", "Lesson.TextEmpty", "Metin bloğu boş.");
                    break;
                case "content":
                    if (!Guid.TryParse(RichText.Str(blocks[i], "contentId"), out var contentId) || contentId == Guid.Empty || RichText.Int(blocks[i]!["versionNo"]) is not (>= 1))
                        issues.Incomplete(at, "Lesson.ContentRef", "Bloğa yayımlanmış bir içerik (contentId, versionNo) seçilmeli.");
                    break;
                default:
                    issues.Structure(at + ".type", "Lesson.BlockType", "Blok türü text ya da content olmalıdır.");
                    break;
            }
        }
        return issues;
    }

    /// <summary>The (contentId, versionNo) pairs a lesson page shows.</summary>
    public static IReadOnlyList<(Guid ContentId, int VersionNo)> LessonItems(JsonNode? body) =>
        (body?["blocks"] as JsonArray ?? []).Where(b => RichText.Str(b, "type") == "content")
            .Select(b => (Guid.TryParse(RichText.Str(b, "contentId"), out var id) ? id : Guid.Empty, RichText.Int(b?["versionNo"]) ?? 0))
            .Where(r => r.Item1 != Guid.Empty && r.Item2 >= 1).ToArray();

    /// <summary>The main file of a media body (assetId at the root), or null.</summary>
    public static Guid? MainAsset(JsonNode? body) => Guid.TryParse(RichText.Str(body, "assetId"), out var id) && id != Guid.Empty ? id : null;

    /// <summary>The caption files of a video body.</summary>
    public static IReadOnlyList<Guid> Captions(JsonNode? body) =>
        (body?["captions"] as JsonArray ?? []).Select(c => Guid.TryParse(RichText.Str(c, "assetId"), out var id) ? id : Guid.Empty).Where(id => id != Guid.Empty).ToArray();

    private static BodyIssueList Media(JsonNode? body, string name, bool video)
    {
        var issues = new BodyIssueList();
        if (body is not JsonObject root) { issues.Structure("$", name + ".NotObject", "Gövde bir nesne olmalıdır."); return issues; }
        Asset(root, "$", video ? "Video dosyası yüklenmemiş." : "Ses dosyası yüklenmemiş.", name, issues);
        Doc(root, "description", issues);
        Doc(root, "transcript", issues);
        if (video && root["poster"] is { } poster)
        {
            if (!Guid.TryParse(RichText.Str(poster, "assetId"), out _)) issues.Structure("$.poster.assetId", "Video.Poster", "Kapak görseli geçersiz.");
            if (string.IsNullOrWhiteSpace(RichText.Str(poster, "alt"))) issues.Incomplete("$.poster.alt", "RichText.AltMissing", "Kapak görselinin alternatif metni yazılmalı.");
        }
        if (video && root["captions"] is { } captionNode)
        {
            if (captionNode is not JsonArray captions || captions.Count > MaxCaptions)
                issues.Structure("$.captions", "Video.Captions", $"Altyazılar en çok {MaxCaptions} öğelik bir liste olmalıdır.");
            else
            {
                var langs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                for (var i = 0; i < captions.Count; i++)
                {
                    var lang = RichText.Str(captions[i], "lang");
                    if (lang is not { Length: >= 2 and <= 10 } || !lang.All(c => char.IsAsciiLetter(c) || c == '-'))
                        issues.Structure($"$.captions[{i}].lang", "Video.CaptionLang", "Dil kodu 2–10 harf olmalıdır (ör. tr, en).");
                    else if (!langs.Add(lang)) issues.Structure($"$.captions[{i}].lang", "Video.CaptionLangTaken", "Bir dilde tek altyazı olabilir.");
                    if (!Guid.TryParse(RichText.Str(captions[i], "assetId"), out _)) issues.Incomplete($"$.captions[{i}].assetId", "Video.CaptionFile", "Altyazı dosyası yüklenmemiş.");
                }
            }
        }
        if (root["chapters"] is { } chapterNode)
        {
            if (chapterNode is not JsonArray chapters || chapters.Count > MaxChapters)
                issues.Structure("$.chapters", name + ".Chapters", $"Bölümler en çok {MaxChapters} öğelik bir liste olmalıdır.");
            else
            {
                double last = -1;
                for (var i = 0; i < chapters.Count; i++)
                {
                    var at = QuestionBody.Num(chapters[i]?["at"]);
                    if (at is not >= 0) issues.Structure($"$.chapters[{i}].at", name + ".ChapterTime", "Bölümün başlangıcı 0 ya da daha büyük bir saniye olmalıdır.");
                    else if (at <= last) issues.Structure($"$.chapters[{i}].at", name + ".ChapterOrder", "Bölümler zaman sırasıyla yazılmalıdır.");
                    else last = at.Value;
                    if (string.IsNullOrWhiteSpace(RichText.Str(chapters[i], "title"))) issues.Incomplete($"$.chapters[{i}].title", name + ".ChapterTitle", "Bölümün adı yazılmalı.");
                }
            }
        }
        return issues;
    }

    private static void Asset(JsonObject root, string path, string missing, string name, BodyIssueList issues)
    {
        if (root["assetId"] is null) issues.Incomplete(path + ".assetId", name + ".FileMissing", missing);
        else if (!Guid.TryParse(RichText.Str(root, "assetId"), out var id) || id == Guid.Empty) issues.Structure(path + ".assetId", name + ".FileInvalid", "Dosya kimliği geçersiz.");
    }

    private static void Doc(JsonObject root, string field, BodyIssueList issues)
    {
        if (root[field] is not null) RichText.Check(root[field], "$." + field, issues);
    }
}
