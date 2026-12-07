using System.Text.Json.Nodes;
using Coaching.Application.CatalogAdministration;
using Coaching.Domain.Entities;
using Coaching.Infrastructure.Catalogs;
using EduPlatform.Shared.Kernel.Exceptions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;

namespace Coaching.Curriculum.IntegrationTests;

/// <summary>
/// ADR-003, step 4a (change feed): after a matching shadow run, Koçluk applies the curriculum service's change sets to its
/// copy in order, writing only curriculum-owned columns, and stops at a change set it cannot apply.
/// </summary>
public sealed class CurriculumSyncPostgresTests
{
    private sealed class Feed : ICurriculumChangeFeed
    {
        public List<CurriculumChangeSetItem> Sets { get; } = [];
        public Task<IReadOnlyList<CurriculumChangeSetItem>> ListAfterAsync(long afterSequence, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<CurriculumChangeSetItem>>(Sets.Where(set => set.Sequence > afterSequence).OrderBy(set => set.Sequence).ToArray());
    }

    private static readonly DateTime Now = new(2026, 12, 7, 15, 0, 0, DateTimeKind.Utc);

    private sealed class Clock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(Now);
    }

    private static CurriculumSyncProcessor Processor(Coaching.Infrastructure.Data.CoachingDbContext db, Feed feed) =>
        new(db, feed, new Clock(), new ConfigurationBuilder().Build(), NullLogger<CurriculumSyncProcessor>.Instance);

    private static string Change(JsonObject upserts, JsonObject? deletes = null) => new JsonObject
    {
        ["format"] = "curriculum-change/v1", ["kind"] = "changes", ["upserts"] = upserts, ["deletes"] = deletes ?? new JsonObject(),
    }.ToJsonString();

    [CurriculumPostgresTests.LocalPostgresFact]
    public async Task Applying_starts_only_at_the_sequence_of_a_recent_matching_shadow_run()
    {
        await using var pg = await CurriculumPostgresTests.Pg.Create(); var f = pg.Data; await f.Seed();
        var processor = Processor(f.Db, new Feed());

        Assert.Equal("Curriculum.SyncNeedsMatch", (await Assert.ThrowsAsync<BusinessRuleException>(() => processor.StartAsync(4, null, default))).Code);
        f.Db.Add(CurriculumShadowRun.Completed(Now.AddHours(-3), Now.AddHours(-3), 4, 0, "{}"));
        await f.Db.SaveChangesAsync();
        Assert.Equal("Curriculum.SyncNeedsMatch", (await Assert.ThrowsAsync<BusinessRuleException>(() => processor.StartAsync(4, null, default))).Code);
        f.Db.Add(CurriculumShadowRun.Completed(Now.AddMinutes(-10), Now.AddMinutes(-9), 4, 2, "{}"));
        await f.Db.SaveChangesAsync();
        Assert.Equal("Curriculum.SyncNeedsMatch", (await Assert.ThrowsAsync<BusinessRuleException>(() => processor.StartAsync(4, null, default))).Code);
        f.Db.Add(CurriculumShadowRun.Completed(Now.AddMinutes(-5), Now.AddMinutes(-4), 4, 0, "{}"));
        await f.Db.SaveChangesAsync();
        Assert.Equal("Curriculum.SyncNeedsMatch", (await Assert.ThrowsAsync<BusinessRuleException>(() => processor.StartAsync(5, null, default))).Code);

        var user = Guid.NewGuid();
        var status = await processor.StartAsync(4, user, default);
        Assert.Equal(4, status.AppliedSequence);
        Assert.Equal((CurriculumSyncKinds.Start, (Guid?)user), (Assert.Single(status.Recent).Kind, status.Recent[0].RecordedBy));
        Assert.Equal("Curriculum.SyncStarted", (await Assert.ThrowsAsync<BusinessRuleException>(() => processor.StartAsync(4, null, default))).Code);
        Assert.Equal(new CurriculumSyncApplyResult(0, 4), await processor.ApplyPendingAsync(default));
    }

    [CurriculumPostgresTests.LocalPostgresFact]
    public async Task Change_sets_are_applied_in_order_keep_Kocluk_s_columns_and_stop_at_one_that_cannot_be_applied()
    {
        await using var pg = await CurriculumPostgresTests.Pg.Create(); var f = pg.Data; var topic = await f.Seed();
        var feed = new Feed();
        var processor = Processor(f.Db, feed);
        Assert.Equal(new CurriculumSyncApplyResult(0, null), await processor.ApplyPendingAsync(default)); // not started: nothing happens

        var copy = JsonNode.Parse(await new CoachingCurriculumCopyReader(f.Db).ReadAsync(default))!.AsObject();
        var row = copy["topics"]!.AsArray().Single(item => item!["Id"]!.GetValue<Guid>() == topic.Id)!.AsObject();
        var link = (JsonObject)copy["topicOutcomes"]!.AsArray().Single()!.DeepClone();
        link["IsApproved"] = false; link["IsRejected"] = true; // links are rejected, never deleted
        var renamed = (JsonObject)row.DeepClone(); renamed["Name"] = "Çarpanlar ve Katlar"; renamed["IsActive"] = false;
        var added = (JsonObject)row.DeepClone(); var addedId = Guid.NewGuid();
        added["Id"] = addedId.ToString(); added["SourceId"] = "topic:math:2"; added["ParentId"] = topic.Id.ToString(); added["Name"] = "Ortak Bölenler";

        f.Db.Add(CurriculumShadowRun.Completed(Now.AddMinutes(-2), Now.AddMinutes(-1), 1, 0, "{}"));
        await f.Db.SaveChangesAsync();
        await processor.StartAsync(1, null, default);

        feed.Sets.Add(new(2, Now, "Konu adı, yeni alt konu, reddedilen bağlantı",
            Change(new JsonObject { ["topics"] = new JsonArray(renamed, added), ["topicOutcomes"] = new JsonArray(link.DeepClone()) })));
        feed.Sets.Add(new(3, Now, "Aynı paket yeniden", Change(new JsonObject { ["topics"] = new JsonArray(renamed.DeepClone()) })));
        feed.Sets.Add(new(5, Now, "Yeni aktarım", """{"kind":"baseline","format":"curriculum-import/v1"}"""));

        await Assert.ThrowsAsync<InvalidDataException>(() => processor.ApplyPendingAsync(default));

        var status = await processor.StatusAsync(default);
        Assert.Equal(3, status.AppliedSequence);
        var entries = status.Recent.OrderBy(entry => entry.Sequence).ToArray();
        Assert.Equal(new[] { 1L, 2, 3 }, entries.Select(entry => entry.Sequence));
        Assert.Equal((3, 0), (entries[1].Upserted, entries[1].Deleted)); // the renamed and the new topic, the rejected link
        Assert.Equal(0, entries[2].Upserted); // nothing differed

        f.Db.ChangeTracker.Clear();
        var updated = await f.Db.StudyCatalogTopics.AsNoTracking().SingleAsync(item => item.Id == topic.Id);
        Assert.Equal(("Çarpanlar ve Katlar", false, topic.EstimatedMinutes), (updated.Name, updated.IsActive, updated.EstimatedMinutes));
        var inserted = await f.Db.StudyCatalogTopics.AsNoTracking().SingleAsync(item => item.Id == addedId);
        // Topic minutes and yield weight come with the change set since 07.12.2026 (ADR-003 B1): the new topic took its row's.
        Assert.Equal((topic.Id, topic.EstimatedMinutes, topic.YieldWeight), (inserted.ParentId, inserted.EstimatedMinutes, inserted.YieldWeight));
        Assert.True(Assert.Single(await f.Db.Set<StudyCatalogTopicOutcome>().AsNoTracking().ToListAsync()).IsRejected);

        // The copy now matches the curriculum the change sets describe.
        var expected = (JsonObject)copy.DeepClone();
        expected["topics"] = new JsonArray(copy["topics"]!.AsArray().Select(item => item!["Id"]!.GetValue<Guid>() == topic.Id ? renamed.DeepClone() : item!.DeepClone())
            .Append(added.DeepClone()).ToArray());
        expected["topicOutcomes"] = new JsonArray(link.DeepClone());
        expected["sequence"] = 3;
        var comparison = CurriculumShadowComparer.Compare(expected.ToJsonString(), await new CoachingCurriculumCopyReader(f.Db).ReadAsync(default));
        Assert.Equal(0, comparison.DifferenceCount);

        feed.Sets.RemoveAll(set => set.Sequence == 5);
        Assert.Equal(new CurriculumSyncApplyResult(0, 3), await processor.ApplyPendingAsync(default));
    }
}
