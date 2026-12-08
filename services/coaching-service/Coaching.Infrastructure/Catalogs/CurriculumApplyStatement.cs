using System.Text;

namespace Coaching.Infrastructure.Catalogs;

/// <summary>
/// One change set as one SQL statement (ADR-003, step 4a): every delete, text capture and upsert is a data-modifying CTE, so
/// Koçluk's composite foreign keys are checked once, when the whole change is in place. The statement returns the number of
/// rows written and deleted. Each list's rows go in their own jsonb parameter (@d_n, @p_n, @u_n).
/// </summary>
public sealed record CurriculumApplyStatement(string Sql, IReadOnlyList<(string Name, string Json)> Parameters)
{
    public static CurriculumApplyStatement? Build(IReadOnlyDictionary<string, string> upserts, IReadOnlyDictionary<string, string> deletes)
    {
        var parts = new List<string>();
        var parameters = new List<(string, string)>();
        var deleted = new List<string>();
        var upserted = new List<string>();
        for (var i = 0; i < CurriculumApplySql.Lists.Count; i++)
        {
            var list = CurriculumApplySql.Lists[i];
            if (deletes.TryGetValue(list.Name, out var keys))
            {
                if (list.Delete is null) throw new InvalidDataException($"\"{list.Name}\" rows are never deleted.");
                parts.Add($"d_{i} AS (\n{list.Delete.Replace("@rows", $"@d_{i}")}\nRETURNING 1)");
                parameters.Add(($"d_{i}", keys));
                deleted.Add($"(SELECT count(*) FROM d_{i})");
            }
        }
        for (var i = 0; i < CurriculumApplySql.Lists.Count; i++)
        {
            var list = CurriculumApplySql.Lists[i];
            if (!upserts.TryGetValue(list.Name, out var rows)) continue;
            if (list.Prepare is not null) parts.Add($"p_{i} AS (\n{list.Prepare.Replace("@rows", $"@u_{i}")}\nRETURNING 1)");
            parts.Add($"u_{i} AS (\n{list.Upsert.Replace("@rows", $"@u_{i}")}\nRETURNING 1)");
            parameters.Add(($"u_{i}", rows));
            upserted.Add($"(SELECT count(*) FROM u_{i})");
        }
        if (parts.Count == 0) return null;
        var sql = new StringBuilder("WITH ").AppendJoin(",\n", parts)
            .Append("\nSELECT (").Append(upserted.Count == 0 ? "0" : string.Join(" + ", upserted)).Append(")::integer AS upserted, (")
            .Append(deleted.Count == 0 ? "0" : string.Join(" + ", deleted)).Append(")::integer AS deleted");
        return new(sql.ToString(), parameters);
    }
}
