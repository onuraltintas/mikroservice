using System.Text.Json.Nodes;
using Content.API.Media;
using Content.Domain;
using Content.Domain.Bodies;

namespace Content.IntegrationTests;

/// <summary>ADR-002 F3: media and lesson bodies, the new upload types and the HLS ladder.</summary>
public sealed class MediaBodyTests
{
    private static string[] Codes(BodyIssueList issues, BodyIssueLevel level) => issues.Items.Where(i => i.Level == level).Select(i => i.Code).ToArray();

    [Fact]
    public void A_video_needs_its_file_and_ordered_chapters_and_one_caption_per_language()
    {
        var id = Guid.NewGuid().ToString();
        Assert.Empty(MediaBodies.Video(JsonNode.Parse($$"""{"assetId":"{{id}}","chapters":[{"at":0,"title":"Giriş"},{"at":30,"title":"Örnek"}],"captions":[{"lang":"tr","assetId":"{{id}}"}]}""")).Items);
        Assert.Equal(new[] { "Video.FileMissing" }, Codes(MediaBodies.Video(new JsonObject()), BodyIssueLevel.Completeness));
        var broken = MediaBodies.Video(JsonNode.Parse($$"""{"assetId":"{{id}}","chapters":[{"at":30,"title":"B"},{"at":10,"title":"A"}],"captions":[{"lang":"tr","assetId":"{{id}}"},{"lang":"TR","assetId":"{{id}}"}]}"""));
        Assert.Equal(new[] { "Video.CaptionLangTaken", "Video.ChapterOrder" }, Codes(broken, BodyIssueLevel.Structure));
        Assert.Empty(MediaBodies.Audio(JsonNode.Parse($$"""{"assetId":"{{id}}"}""")).Items);
        Assert.Equal(new[] { "Document.FileMissing" }, Codes(MediaBodies.Document(new JsonObject()), BodyIssueLevel.Completeness));
    }

    [Fact]
    public void A_lesson_page_has_text_and_content_blocks()
    {
        var id = Guid.NewGuid();
        var lesson = JsonNode.Parse($$$"""{"blocks":[{"id":"a","type":"text","content":{"type":"doc","content":[{"type":"paragraph","content":[{"type":"text","text":"x"}]}]}},{"id":"b","type":"content","contentId":"{{{id}}}","versionNo":2}]}""");
        Assert.Empty(MediaBodies.Lesson(lesson).Items);
        Assert.Equal(new[] { (id, 2) }, MediaBodies.LessonItems(lesson).ToArray());
        Assert.Equal(new[] { "Lesson.Empty" }, Codes(MediaBodies.Lesson(JsonNode.Parse("""{"blocks":[]}""")), BodyIssueLevel.Completeness));
        Assert.Equal(new[] { "Lesson.BlockType" }, Codes(MediaBodies.Lesson(JsonNode.Parse("""{"blocks":[{"id":"a","type":"html"}]}""")), BodyIssueLevel.Structure));
    }

    [Fact]
    public void Video_audio_and_captions_are_known_by_their_bytes()
    {
        byte[] Ftyp(string brand) => [0, 0, 0, 0x18, .."ftyp"u8.ToArray(), .. System.Text.Encoding.ASCII.GetBytes(brand), 0, 0, 0, 0];
        Assert.Equal("video/mp4", ContentAssetRules.Sniff(Ftyp("isom"))?.MediaType);
        Assert.Equal("audio/mp4", ContentAssetRules.Sniff(Ftyp("M4A "))?.MediaType);
        Assert.Equal("text/vtt", ContentAssetRules.Sniff("﻿WEBVTT\n\n"u8.ToArray())?.MediaType);
        Assert.Null(ContentAssetRules.Sniff("WEBVTTX"u8.ToArray()));
    }

    [Fact]
    public void The_hls_ladder_never_upscales()
    {
        Assert.Equal(new[] { 360, 720 }, FfmpegTranscoder.Plan(720).Select(r => r.Height).ToArray());
        Assert.Equal(new[] { 360, 720, 1080 }, FfmpegTranscoder.Plan(2160).Select(r => r.Height).ToArray());
        Assert.Equal(new[] { 240 }, FfmpegTranscoder.Plan(240).Select(r => r.Height).ToArray());
    }

    [Fact]
    public void A_job_retries_twice_then_fails_and_an_author_can_start_it_again()
    {
        var job = MediaJob.ForVideo(Guid.NewGuid(), DateTime.UtcNow);
        for (var i = 0; i < 3; i++) { job.Start(DateTime.UtcNow, TimeSpan.FromHours(1)); job.Fail("x", DateTime.UtcNow); }
        Assert.Equal(MediaJobStatus.Failed, job.Status);
        job.Retry();
        Assert.Equal((MediaJobStatus.Queued, 0), (job.Status, job.Attempts));
    }
}
