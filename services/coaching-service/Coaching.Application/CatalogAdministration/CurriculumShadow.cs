using System.Text.Json;

namespace Coaching.Application.CatalogAdministration;

/// <summary>The curriculum service's snapshot (GET /internal/curriculum/v1/snapshot), as JSON text.</summary>
public interface ICurriculumSnapshotSource
{
    Task<string> GetSnapshotJsonAsync(CancellationToken cancellationToken);
}

public static class CurriculumShadowDifferenceKinds
{
    /// <summary>The curriculum has the row; Koçluk does not.</summary>
    public const string OnlyInCurriculum = "OnlyInCurriculum";
    /// <summary>Koçluk has the row; the curriculum does not.</summary>
    public const string OnlyInCoaching = "OnlyInCoaching";
    /// <summary>Both have the row; some compared columns differ.</summary>
    public const string Different = "Different";
}

public sealed record CurriculumShadowListResult(string Name, int CurriculumRows, int CoachingRows, int OnlyInCurriculum, int OnlyInCoaching, int Different)
{
    public int DifferenceCount => OnlyInCurriculum + OnlyInCoaching + Different;
}

/// <param name="Key">The row's key values joined with "/" (for example "topicId/outcomeId").</param>
public sealed record CurriculumShadowDifference(string List, string Key, string Kind, IReadOnlyList<string> Columns);

public sealed record CurriculumShadowComparison(long Sequence, IReadOnlyList<CurriculumShadowListResult> Lists, IReadOnlyList<CurriculumShadowDifference> Samples)
{
    public int DifferenceCount => Lists.Sum(list => list.DifferenceCount);
}

public sealed record CurriculumShadowRunResponse(Guid Id, DateTime StartedAt, DateTime FinishedAt, string Outcome, long? CurriculumSequence,
    int DifferenceCount, JsonElement Summary, string? Error);

/// <summary>
/// ADR-003, step 3: compares the curriculum service's snapshot with Koçluk's copy, list by list and row by row, on the columns
/// Koçluk keeps (CurriculumShadowShape). Columns only the curriculum has (micro outcomes' parents) are not compared.
/// </summary>
public static class CurriculumShadowComparer
{
    public const int MaxSamples = 50;

    public static CurriculumShadowComparison Compare(string curriculumJson, string coachingJson)
    {
        using var curriculum = Parse(curriculumJson, "curriculum snapshot");
        using var coaching = Parse(coachingJson, "Koçluk copy");
        if (!curriculum.RootElement.TryGetProperty("sequence", out var sequenceElement) || !sequenceElement.TryGetInt64(out var sequence) || sequence < 0)
            throw new InvalidDataException("The curriculum snapshot has no change-set sequence.");

        var lists = new List<CurriculumShadowListResult>();
        var samples = new List<CurriculumShadowDifference>();
        void Sample(CurriculumShadowDifference difference) { if (samples.Count < MaxSamples) samples.Add(difference); }

        foreach (var shape in CurriculumShadowShape.Lists)
        {
            var theirs = Index(curriculum.RootElement, shape, "curriculum snapshot");
            var ours = Index(coaching.RootElement, shape, "Koçluk copy");
            int onlyInCurriculum = 0, onlyInCoaching = 0, different = 0;
            foreach (var (key, row) in theirs)
            {
                if (!ours.TryGetValue(key, out var copy))
                {
                    onlyInCurriculum++;
                    Sample(new(shape.Name, key, CurriculumShadowDifferenceKinds.OnlyInCurriculum, []));
                    continue;
                }

                var columns = shape.Columns.Where(column => !Same(Value(row, column), Value(copy, column))).ToArray();
                if (columns.Length == 0) continue;
                different++;
                Sample(new(shape.Name, key, CurriculumShadowDifferenceKinds.Different, columns));
            }

            foreach (var key in ours.Keys.Where(key => !theirs.ContainsKey(key)))
            {
                onlyInCoaching++;
                Sample(new(shape.Name, key, CurriculumShadowDifferenceKinds.OnlyInCoaching, []));
            }

            lists.Add(new(shape.Name, theirs.Count, ours.Count, onlyInCurriculum, onlyInCoaching, different));
        }

        return new(sequence, lists, samples);
    }

    private static JsonDocument Parse(string json, string what)
    {
        JsonDocument document;
        try { document = JsonDocument.Parse(json); }
        catch (JsonException error) { throw new InvalidDataException($"The {what} is not JSON.", error); }
        if (document.RootElement.ValueKind != JsonValueKind.Object ||
            !document.RootElement.TryGetProperty("format", out var format) || format.ValueKind != JsonValueKind.String ||
            format.GetString() != CurriculumShadowShape.Format)
        {
            document.Dispose();
            throw new InvalidDataException($"The {what} is not a {CurriculumShadowShape.Format} document.");
        }
        return document;
    }

    /// <summary>Rows keyed in insertion order (the queries sort by key), so samples come out in a stable order.</summary>
    private static Dictionary<string, JsonElement> Index(JsonElement root, CurriculumShadowList shape, string what)
    {
        if (!root.TryGetProperty(shape.Name, out var rows) || rows.ValueKind != JsonValueKind.Array)
            throw new InvalidDataException($"The {what} has no \"{shape.Name}\" list.");
        var index = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        foreach (var row in rows.EnumerateArray())
        {
            if (row.ValueKind != JsonValueKind.Object) throw new InvalidDataException($"The {what} has a \"{shape.Name}\" row that is not an object.");
            var key = string.Join('/', shape.Keys.Select(column => KeyPart(row, column, shape.Name, what)));
            if (!index.TryAdd(key, row)) throw new InvalidDataException($"The {what} has \"{shape.Name}\" {key} twice.");
        }
        return index;
    }

    private static string KeyPart(JsonElement row, string column, string list, string what) =>
        row.TryGetProperty(column, out var value) && value.ValueKind == JsonValueKind.String && !string.IsNullOrEmpty(value.GetString())
            ? value.GetString()!
            : throw new InvalidDataException($"The {what} has a \"{list}\" row without {column}.");

    private static JsonElement? Value(JsonElement row, string column) =>
        row.TryGetProperty(column, out var value) && value.ValueKind != JsonValueKind.Null ? value : null;

    private static bool Same(JsonElement? left, JsonElement? right) =>
        left is null || right is null ? left is null && right is null : JsonElement.DeepEquals(left.Value, right.Value);
}
