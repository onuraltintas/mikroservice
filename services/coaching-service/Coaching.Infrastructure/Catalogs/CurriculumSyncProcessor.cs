using System.Text.Json;
using Coaching.Application.CatalogAdministration;
using Coaching.Domain.Entities;
using Coaching.Infrastructure.Data;
using EduPlatform.Shared.Kernel.Exceptions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Npgsql;
using NpgsqlTypes;

namespace Coaching.Infrastructure.Catalogs;

/// <summary>
/// ADR-003, step 4a: applies the curriculum service's change sets to Koçluk's copy, in sequence order, one transaction and one
/// statement each (CurriculumApplyStatement).
/// Only curriculum-owned columns are written (CurriculumApplySql); topic minutes and yield weight stay Koçluk's. Applying
/// starts only after a shadow run matched at the starting sequence, and stops at the first change set it cannot apply.
/// </summary>
public sealed class CurriculumSyncProcessor(CoachingDbContext db, ICurriculumChangeFeed feed, TimeProvider clock, IConfiguration configuration,
    ILogger<CurriculumSyncProcessor> logger)
{
    /// <summary>How recent the matching shadow run must be when applying starts.</summary>
    public static readonly TimeSpan StartWithin = TimeSpan.FromHours(1);
    // Two Koçluk instances never apply at once: the second waits, then sees the change set applied.
    private const long ApplyLock = 0x4355_5252_5359_4e43; // "CURRSYNC"

    public bool Enabled => configuration.GetValue("Curriculum:Sync:Enabled", false);

    public async Task<CurriculumSyncStatus> StatusAsync(CancellationToken cancellationToken)
    {
        var recent = await db.CurriculumSyncEntries.AsNoTracking().OrderByDescending(entry => entry.Sequence).Take(20).ToListAsync(cancellationToken);
        return new(Enabled, recent.Count == 0 ? null : recent[0].Sequence,
            recent.Select(entry => new CurriculumSyncEntryResponse(entry.Sequence, entry.Kind, entry.RecordedAt, entry.RecordedBy,
                entry.Upserted, entry.Deleted, entry.Summary)).ToArray());
    }

    public async Task<CurriculumSyncStatus> StartAsync(long sequence, Guid? startedBy, CancellationToken cancellationToken)
    {
        if (await db.CurriculumSyncEntries.AnyAsync(cancellationToken))
            throw new BusinessRuleException("Curriculum.SyncStarted", "Müfredat değişiklikleri zaten uygulanıyor.");
        var now = clock.GetUtcNow().UtcDateTime;
        var last = await db.CurriculumShadowRuns.AsNoTracking().OrderByDescending(run => run.StartedAt).FirstOrDefaultAsync(cancellationToken);
        if (last is null || last.Outcome != CurriculumShadowOutcomes.Match || last.CurriculumSequence != sequence || last.FinishedAt < now - StartWithin)
            throw new BusinessRuleException("Curriculum.SyncNeedsMatch",
                $"Başlamak için son bir saat içindeki en son gölge karşılaştırması {sequence} numaralı pakette farksız eşleşmiş olmalı.");
        db.CurriculumSyncEntries.Add(CurriculumSyncEntry.Started(sequence, now, startedBy));
        await db.SaveChangesAsync(cancellationToken);
        logger.LogInformation("Curriculum sync started after change set {Sequence}.", sequence);
        return await StatusAsync(cancellationToken);
    }

    public async Task<CurriculumSyncApplyResult> ApplyPendingAsync(CancellationToken cancellationToken)
    {
        var applied = 0;
        var position = await PositionAsync(cancellationToken);
        if (position is null) return new(0, null);
        while (true)
        {
            var page = await feed.ListAfterAsync(position.Value, cancellationToken);
            if (page.Count == 0) return new(applied, position);
            foreach (var changeSet in page.OrderBy(item => item.Sequence))
            {
                if (changeSet.Sequence <= position) continue;
                await ApplyAsync(changeSet, cancellationToken);
                position = changeSet.Sequence;
                applied++;
            }
        }
    }

    private async Task<long?> PositionAsync(CancellationToken cancellationToken) =>
        await db.CurriculumSyncEntries.AsNoTracking().MaxAsync(entry => (long?)entry.Sequence, cancellationToken);

    private async Task ApplyAsync(CurriculumChangeSetItem changeSet, CancellationToken cancellationToken)
    {
        var (upserts, deletes) = Read(changeSet);
        await db.Database.CreateExecutionStrategy().ExecuteAsync(async token =>
        {
            db.ChangeTracker.Clear();
            await using var transaction = await db.Database.BeginTransactionAsync(token);
            await db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock({0})", [ApplyLock], token);
            if (await PositionAsync(token) >= changeSet.Sequence) return; // another instance was first
            int upserted = 0, deleted = 0;
            if (CurriculumApplyStatement.Build(upserts, deletes) is { } statement)
            {
                await using var command = db.Database.GetDbConnection().CreateCommand();
                command.Transaction = transaction.GetDbTransaction();
                command.CommandText = statement.Sql;
                foreach (var (name, json) in statement.Parameters)
                    command.Parameters.Add(new NpgsqlParameter(name, NpgsqlDbType.Jsonb) { Value = json });
                await using var reader = await command.ExecuteReaderAsync(token);
                if (await reader.ReadAsync(token)) (upserted, deleted) = (reader.GetInt32(0), reader.GetInt32(1));
            }
            db.CurriculumSyncEntries.Add(CurriculumSyncEntry.Applied(changeSet.Sequence, clock.GetUtcNow().UtcDateTime, upserted, deleted, changeSet.Summary));
            await db.SaveChangesAsync(token);
            await transaction.CommitAsync(token);
            logger.LogInformation("Curriculum change set {Sequence} applied: {Upserted} rows written, {Deleted} deleted.", changeSet.Sequence, upserted, deleted);
        }, cancellationToken);
    }

    /// <summary>The lists of a curriculum-change/v1 change set; anything else (an import baseline) cannot be applied.</summary>
    internal static (Dictionary<string, string> Upserts, Dictionary<string, string> Deletes) Read(CurriculumChangeSetItem changeSet)
    {
        using var payload = Parse(changeSet);
        var root = payload.RootElement;
        if (root.ValueKind != JsonValueKind.Object || Text(root, "format") != CurriculumApplySql.Format || Text(root, "kind") != "changes")
            throw new InvalidDataException($"Change set {changeSet.Sequence} is not a {CurriculumApplySql.Format} change; " +
                "an import after the start needs a new shadow match and a new start.");
        return (Lists(root, "upserts", changeSet.Sequence, deleting: false), Lists(root, "deletes", changeSet.Sequence, deleting: true));
    }

    private static JsonDocument Parse(CurriculumChangeSetItem changeSet)
    {
        try { return JsonDocument.Parse(changeSet.Payload); }
        catch (JsonException error) { throw new InvalidDataException($"Change set {changeSet.Sequence} is not JSON.", error); }
    }

    private static string? Text(JsonElement root, string name) =>
        root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static Dictionary<string, string> Lists(JsonElement root, string name, long sequence, bool deleting)
    {
        var lists = new Dictionary<string, string>(StringComparer.Ordinal);
        if (!root.TryGetProperty(name, out var section)) return lists;
        if (section.ValueKind != JsonValueKind.Object) throw new InvalidDataException($"Change set {sequence}: \"{name}\" is not an object.");
        foreach (var list in section.EnumerateObject())
        {
            var shape = CurriculumApplySql.Lists.SingleOrDefault(item => item.Name == list.Name)
                ?? throw new InvalidDataException($"Change set {sequence}: unknown list \"{list.Name}\".");
            if (deleting && shape.Delete is null) throw new InvalidDataException($"Change set {sequence}: \"{list.Name}\" rows are never deleted.");
            if (list.Value.ValueKind != JsonValueKind.Array) throw new InvalidDataException($"Change set {sequence}: \"{list.Name}\" is not a list.");
            if (list.Value.GetArrayLength() > 0) lists[list.Name] = list.Value.GetRawText();
        }
        return lists;
    }
}
