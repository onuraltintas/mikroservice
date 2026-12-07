using System.Text.Json;
using System.Text.Json.Nodes;
using Coaching.Application.CatalogAdministration;
using Coaching.Domain.Entities;
using Coaching.Infrastructure.Catalogs;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;

namespace Coaching.Curriculum.IntegrationTests;

/// <summary>
/// ADR-003, step 3 (shadow mode): Koçluk compares its copy of the curriculum with the curriculum service's snapshot, row by row,
/// and only counts the differences. It never writes a catalog row.
/// </summary>
public sealed class CurriculumShadowComparerTests
{
    private const string Topic = "10000000-0000-4000-8000-000000000001";
    private const string Outcome = "10000000-0000-4000-8000-000000000002";

    internal static JsonObject Document(long? sequence = null)
    {
        var document = new JsonObject { ["format"] = "curriculum-import/v1" };
        if (sequence is not null) document["sequence"] = sequence;
        foreach (var list in CurriculumShadowShape.Lists) document[list.Name] = new JsonArray();
        return document;
    }

    private static JsonObject TopicRow(string id, string name) => new()
    {
        ["Id"] = id, ["Source"] = "km", ["SourceId"] = "t-" + id[^1], ["LessonId"] = Topic, ["UnitId"] = Topic, ["ParentId"] = null,
        ["Name"] = name, ["DisplayOrder"] = 1, ["IsActive"] = true,
    };

    private static JsonObject Link(string reviewedAt) => new()
    {
        ["TopicId"] = Topic, ["OutcomeId"] = Outcome, ["IsApproved"] = true, ["IsRejected"] = false, ["Evidence"] = "KM eşleme",
        ["ReviewedBy"] = null, ["ReviewedAt"] = reviewedAt,
    };

    [Fact]
    public void The_same_catalog_has_no_differences_and_curriculum_only_columns_are_not_compared()
    {
        var curriculum = Document(sequence: 7);
        var coaching = Document();
        curriculum["topics"]!.AsArray().Add(TopicRow(Topic, "Çarpanlar"));
        coaching["topics"]!.AsArray().Add(TopicRow(Topic, "Çarpanlar"));
        var withParent = new JsonObject { ["Id"] = Outcome, ["EditionId"] = Topic, ["OfficialTopicId"] = Topic, ["ParentOutcomeId"] = Topic,
            ["Code"] = "M.1", ["Name"] = "Kazanım", ["Notes"] = "", ["SourcePage"] = 3, ["SourceKind"] = "Official", ["SourceUrl"] = null,
            ["DisplayOrder"] = 1, ["IsArchived"] = false };
        curriculum["outcomes"]!.AsArray().Add(withParent);
        var copy = withParent.DeepClone().AsObject(); copy.Remove("ParentOutcomeId");
        coaching["outcomes"]!.AsArray().Add(copy);

        var result = CurriculumShadowComparer.Compare(curriculum.ToJsonString(), coaching.ToJsonString());

        Assert.Equal(7, result.Sequence);
        Assert.Equal(0, result.DifferenceCount);
        Assert.Empty(result.Samples);
        var topics = result.Lists.Single(list => list.Name == "topics");
        Assert.Equal((1, 1), (topics.CurriculumRows, topics.CoachingRows));
        Assert.Equal(CurriculumShadowShape.Lists.Select(list => list.Name), result.Lists.Select(list => list.Name));
    }

    [Fact]
    public void Changed_missing_and_extra_rows_are_counted_with_their_keys_and_columns()
    {
        const string extra = "10000000-0000-4000-8000-000000000009";
        const string missing = "10000000-0000-4000-8000-000000000008";
        var curriculum = Document(sequence: 3);
        var coaching = Document();
        curriculum["topics"]!.AsArray().Add(TopicRow(Topic, "Çarpanlar"));
        curriculum["topics"]!.AsArray().Add(TopicRow(missing, "Üslü Sayılar"));
        var renamed = TopicRow(Topic, "Çarpanlar ve Katlar"); renamed["IsActive"] = false;
        coaching["topics"]!.AsArray().Add(renamed);
        coaching["topics"]!.AsArray().Add(TopicRow(extra, "Yeni Konu"));
        curriculum["topicOutcomes"]!.AsArray().Add(Link("2026-12-07T09:00:00.000000Z"));
        coaching["topicOutcomes"]!.AsArray().Add(Link("2026-12-07T09:00:01.000000Z"));

        var result = CurriculumShadowComparer.Compare(curriculum.ToJsonString(), coaching.ToJsonString());

        Assert.Equal(4, result.DifferenceCount);
        var topics = result.Lists.Single(list => list.Name == "topics");
        Assert.Equal((1, 1, 1), (topics.OnlyInCurriculum, topics.OnlyInCoaching, topics.Different));
        Assert.Equal(1, result.Lists.Single(list => list.Name == "topicOutcomes").Different);
        Assert.Contains(result.Samples, sample => sample is { List: "topics", Kind: CurriculumShadowDifferenceKinds.Different } &&
            sample.Key == Topic && sample.Columns.SequenceEqual(new[] { "Name", "IsActive" }));
        Assert.Contains(result.Samples, sample => sample is { List: "topics", Kind: CurriculumShadowDifferenceKinds.OnlyInCurriculum, Key: missing });
        Assert.Contains(result.Samples, sample => sample is { List: "topics", Kind: CurriculumShadowDifferenceKinds.OnlyInCoaching, Key: extra });
        Assert.Contains(result.Samples, sample => sample is { List: "topicOutcomes", Key: $"{Topic}/{Outcome}" } && sample.Columns.SequenceEqual(new[] { "ReviewedAt" }));
    }

    [Fact]
    public void Samples_are_capped_but_every_difference_is_counted()
    {
        var curriculum = Document(sequence: 1);
        var coaching = Document();
        for (var i = 0; i < CurriculumShadowComparer.MaxSamples + 10; i++)
            curriculum["topics"]!.AsArray().Add(TopicRow($"20000000-0000-4000-8000-{i:D12}", "Konu"));

        var result = CurriculumShadowComparer.Compare(curriculum.ToJsonString(), coaching.ToJsonString());

        Assert.Equal(CurriculumShadowComparer.MaxSamples + 10, result.DifferenceCount);
        Assert.Equal(CurriculumShadowComparer.MaxSamples, result.Samples.Count);
    }

    [Theory]
    [InlineData("format")]
    [InlineData("list")]
    [InlineData("duplicate")]
    [InlineData("sequence")]
    public void A_document_that_is_not_a_snapshot_is_rejected(string problem)
    {
        var curriculum = Document(sequence: 1);
        var coaching = Document();
        switch (problem)
        {
            case "format": curriculum["format"] = "curriculum-import/v0"; break;
            case "list": coaching.Remove("units"); break;
            case "duplicate":
                coaching["topics"]!.AsArray().Add(TopicRow(Topic, "A"));
                coaching["topics"]!.AsArray().Add(TopicRow(Topic, "B"));
                break;
            case "sequence": curriculum.Remove("sequence"); break;
        }

        Assert.Throws<InvalidDataException>(() => CurriculumShadowComparer.Compare(curriculum.ToJsonString(), coaching.ToJsonString()));
    }
}

public sealed class CurriculumShadowPostgresTests
{
    private sealed class Clock(DateTimeOffset now) : TimeProvider
    {
        private DateTimeOffset now = now;
        public override DateTimeOffset GetUtcNow() => now;
        public void Advance(TimeSpan by) => now += by;
    }

    private sealed class Snapshot(Func<Task<string>> next) : ICurriculumSnapshotSource
    {
        public Task<string> GetSnapshotJsonAsync(CancellationToken cancellationToken) => next();
    }

    private static string WithSequence(string coachingCopy, long sequence)
    {
        var document = JsonNode.Parse(coachingCopy)!.AsObject();
        document["sequence"] = sequence;
        return document.ToJsonString();
    }

    [CurriculumPostgresTests.LocalPostgresFact]
    public async Task Kocluk_reads_its_copy_in_the_snapshot_shape_without_curriculum_only_columns()
    {
        await using var pg = await CurriculumPostgresTests.Pg.Create(); var f = pg.Data; var topic = await f.Seed();

        using var copy = JsonDocument.Parse(await new CoachingCurriculumCopyReader(f.Db).ReadAsync(CancellationToken.None));
        var root = copy.RootElement;

        Assert.Equal("curriculum-import/v1", root.GetProperty("format").GetString());
        Assert.False(root.TryGetProperty("sequence", out _));
        Assert.Contains(root.GetProperty("topics").EnumerateArray(), row => row.GetProperty("Id").GetGuid() == topic.Id);
        var outcome = Assert.Single(root.GetProperty("outcomes").EnumerateArray());
        Assert.False(outcome.TryGetProperty("ParentOutcomeId", out _));
        // Since 07.12.2026 topic minutes and yield weight are curriculum data (ADR-003 B1), so the copy carries them too.
        Assert.True(root.GetProperty("topics")[0].TryGetProperty("EstimatedMinutes", out _));
        var link = Assert.Single(root.GetProperty("topicOutcomes").EnumerateArray());
        Assert.Matches(@"^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}\.\d{6}Z$", link.GetProperty("ReviewedAt").GetString());
        foreach (var list in CurriculumShadowShape.Lists) Assert.Equal(JsonValueKind.Array, root.GetProperty(list.Name).ValueKind);
    }

    [CurriculumPostgresTests.LocalPostgresFact]
    public async Task A_run_records_a_match_differences_or_a_failure_and_never_writes_the_catalog()
    {
        await using var pg = await CurriculumPostgresTests.Pg.Create(); var f = pg.Data; var topic = await f.Seed();
        var clock = new Clock(new DateTimeOffset(2026, 12, 7, 12, 0, 0, TimeSpan.Zero));
        var copy = await new CoachingCurriculumCopyReader(f.Db).ReadAsync(CancellationToken.None);
        var answer = () => Task.FromResult(WithSequence(copy, 1));
        var processor = new CurriculumShadowProcessor(f.Db, new CoachingCurriculumCopyReader(f.Db), new Snapshot(() => answer()), clock,
            NullLogger<CurriculumShadowProcessor>.Instance);
        f.Db.Add(CurriculumShadowRun.Failed(clock.GetUtcNow().UtcDateTime.AddDays(-CurriculumShadowProcessor.KeepDays - 1),
            clock.GetUtcNow().UtcDateTime.AddDays(-CurriculumShadowProcessor.KeepDays - 1), "eski"));
        await f.Db.SaveChangesAsync(); f.Db.ChangeTracker.Clear();

        var match = await processor.RunAsync(CancellationToken.None);
        Assert.Equal(CurriculumShadowOutcomes.Match, match.Outcome);
        Assert.Equal((1L, 0), (match.CurriculumSequence, match.DifferenceCount));

        var changed = JsonNode.Parse(copy)!.AsObject();
        changed["topics"]!.AsArray().Single(row => row!["Id"]!.GetValue<Guid>() == topic.Id)!["Name"] = "Çarpanlar ve Katlar";
        changed["sequence"] = 2;
        answer = () => Task.FromResult(changed.ToJsonString());
        clock.Advance(TimeSpan.FromHours(1));
        var differences = await processor.RunAsync(CancellationToken.None);
        Assert.Equal(CurriculumShadowOutcomes.Differences, differences.Outcome);
        Assert.Equal((2L, 1), (differences.CurriculumSequence, differences.DifferenceCount));
        Assert.Contains(topic.Id.ToString(), differences.Summary.GetRawText());

        answer = () => Task.FromException<string>(new HttpRequestException("curriculum-service is down"));
        clock.Advance(TimeSpan.FromHours(1));
        var failed = await processor.RunAsync(CancellationToken.None);
        Assert.Equal(CurriculumShadowOutcomes.Failed, failed.Outcome);
        Assert.Null(failed.CurriculumSequence);
        Assert.Contains("curriculum-service is down", failed.Error);

        f.Db.ChangeTracker.Clear();
        var runs = await f.Db.CurriculumShadowRuns.AsNoTracking().OrderBy(run => run.StartedAt).ToListAsync();
        Assert.Equal(new[] { CurriculumShadowOutcomes.Match, CurriculumShadowOutcomes.Differences, CurriculumShadowOutcomes.Failed },
            runs.Select(run => run.Outcome).ToArray()); // the run older than the keep period is gone
        Assert.Equal("Çarpanlar", (await f.Db.StudyCatalogTopics.AsNoTracking().SingleAsync(row => row.Id == topic.Id)).Name);
        Assert.Equal(runs.Select(run => run.Id).Reverse(), (await processor.ListAsync(10, CancellationToken.None)).Select(run => run.Id));
    }
}
