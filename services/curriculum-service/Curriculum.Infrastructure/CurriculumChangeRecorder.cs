using System.Text.Json;
using System.Text.Json.Nodes;
using Curriculum.Domain;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using NpgsqlTypes;

namespace Curriculum.Infrastructure;

/// <summary>
/// The rows an edit touched, by key (ADR-003, step 4a). Keys are anonymous objects with exactly the list's key columns,
/// for example <c>Upsert("topics", new { Id = topicId })</c> or <c>Delete("topicOutcomes", new { TopicId = t, OutcomeId = o })</c>.
/// </summary>
public sealed class CurriculumChanges
{
    private readonly Dictionary<string, Dictionary<string, JsonObject>> upserts = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Dictionary<string, JsonObject>> deletes = new(StringComparer.Ordinal);

    public bool IsEmpty => upserts.Count == 0 && deletes.Count == 0;

    public CurriculumChanges Upsert(string list, object key) => Add(upserts, deletes, list, key, deleting: false);

    /// <summary>Link rows only (outcome sources, YKS scopes, edition–lesson bindings); a topic–outcome link is rejected instead.</summary>
    public CurriculumChanges Delete(string list, object key) => Add(deletes, upserts, list, key, deleting: true);

    internal IReadOnlyDictionary<string, JsonObject>? UpsertsOf(string list) => upserts.GetValueOrDefault(list);
    internal IReadOnlyDictionary<string, JsonObject>? DeletesOf(string list) => deletes.GetValueOrDefault(list);

    private CurriculumChanges Add(Dictionary<string, Dictionary<string, JsonObject>> into, Dictionary<string, Dictionary<string, JsonObject>> other,
        string list, object key, bool deleting)
    {
        var shape = CurriculumChangeSql.Lists.SingleOrDefault(item => item.Name == list)
            ?? throw new ArgumentException($"Unknown curriculum list \"{list}\".", nameof(list));
        if (deleting && !shape.Deletable) throw new ArgumentException($"Rows of \"{list}\" are deactivated, never deleted.", nameof(list));
        var node = JsonSerializer.SerializeToNode(key) as JsonObject ?? throw new ArgumentException("A key is an object.", nameof(key));
        if (!node.Select(property => property.Key).Order(StringComparer.Ordinal).SequenceEqual(shape.Keys.Order(StringComparer.Ordinal)))
            throw new ArgumentException($"A \"{list}\" key has exactly {string.Join(", ", shape.Keys)}.", nameof(key));
        var text = new JsonObject();
        foreach (var column in shape.Keys)
        {
            var value = node[column]?.ToString();
            if (string.IsNullOrEmpty(value)) throw new ArgumentException($"A \"{list}\" key needs {column}.", nameof(key));
            text[column] = value; // uuids serialize in the lower-case form the database prints
        }

        var id = string.Join('/', shape.Keys.Select(column => text[column]!.GetValue<string>()));
        if (other.GetValueOrDefault(list)?.ContainsKey(id) == true)
            throw new ArgumentException($"\"{list}\" {id} cannot be both kept and deleted in one change set.", nameof(key));
        (into.TryGetValue(list, out var rows) ? rows : into[list] = new(StringComparer.Ordinal))[id] = text;
        return this;
    }
}

/// <summary>
/// Records an edit of the curriculum as one change set (curriculum-change/v1), inside the edit's own transaction and after
/// its rows are saved: the kept rows as they now are (snapshot shape), the deleted link rows by key. Change sets are
/// written one at a time (a lock on change_sets until commit), so their sequence numbers become visible in order and a
/// read copy that asks for "after n" never skips one.
/// </summary>
public sealed class CurriculumChangeRecorder(CurriculumDbContext db)
{
    public async Task<long?> RecordAsync(string summary, Guid? publishedBy, DateTime publishedAt, CurriculumChanges changes, CancellationToken cancellationToken)
    {
        if (db.Database.CurrentTransaction is null)
            throw new InvalidOperationException("A change set is recorded in the transaction of the edit it describes.");
        if (changes.IsEmpty) return null;
        await db.Database.ExecuteSqlRawAsync("LOCK TABLE curriculum.change_sets IN SHARE ROW EXCLUSIVE MODE", cancellationToken);

        var upserts = new JsonObject();
        var deletes = new JsonObject();
        foreach (var list in CurriculumChangeSql.Lists)
        {
            if (changes.UpsertsOf(list.Name) is { Count: > 0 } kept)
            {
                var rows = JsonNode.Parse(await RowsAsync(list, kept.Values, cancellationToken))!.AsArray();
                if (rows.Count != kept.Count)
                    throw new InvalidOperationException($"\"{list.Name}\": {kept.Count - rows.Count} of the recorded rows do not exist; save the edit first.");
                upserts[list.Name] = rows;
            }

            if (changes.DeletesOf(list.Name) is { Count: > 0 } gone)
            {
                var left = JsonNode.Parse(await RowsAsync(list, gone.Values, cancellationToken))!.AsArray();
                if (left.Count > 0) throw new InvalidOperationException($"\"{list.Name}\": a row recorded as deleted still exists; delete it first.");
                deletes[list.Name] = new JsonArray(gone.Values.Select(key => (JsonNode)key.DeepClone()).ToArray());
            }
        }

        var payload = new JsonObject
        {
            ["format"] = CurriculumChangeSql.Format,
            ["kind"] = "changes",
            ["upserts"] = upserts,
            ["deletes"] = deletes,
        };
        var changeSet = CurriculumChangeSet.Create(publishedAt, publishedBy, summary, payload.ToJsonString());
        db.ChangeSets.Add(changeSet);
        await db.SaveChangesAsync(cancellationToken);
        return changeSet.Sequence;
    }

    private Task<string> RowsAsync(CurriculumChangeList list, IEnumerable<JsonObject> keys, CancellationToken cancellationToken) =>
        db.Database.SqlQueryRaw<string>(list.RowsByKey,
                new NpgsqlParameter("keys", NpgsqlDbType.Jsonb) { Value = new JsonArray(keys.Select(key => (JsonNode)key.DeepClone()).ToArray()).ToJsonString() })
            .SingleAsync(cancellationToken);
}
