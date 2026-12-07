namespace Content.Domain.Bodies;

/// <summary>
/// How bad a problem in a content body is. A <see cref="Structure"/> issue means the body is not what the schema
/// allows (an unknown node, a wrong field type): it can't be saved. A <see cref="Completeness"/> issue means the
/// draft is not finished yet (no correct answer, an image without alternative text): it can be saved, but not sent
/// to review.
/// </summary>
public enum BodyIssueLevel
{
    Structure,
    Completeness
}

/// <param name="Path">A JSON path into the body, e.g. <c>$.parts[0].interaction.choices[1]</c>, so the editor can point at the field.</param>
/// <param name="Code">A stable code the editor can translate or match on.</param>
/// <param name="Message">A Turkish message for the author.</param>
public sealed record BodyIssue(BodyIssueLevel Level, string Path, string Code, string Message);

/// <summary>Collects issues while a body is walked.</summary>
public sealed class BodyIssueList
{
    private readonly List<BodyIssue> _items = [];

    public IReadOnlyList<BodyIssue> Items => _items;
    public bool HasStructureIssues => _items.Any(item => item.Level == BodyIssueLevel.Structure);
    public bool HasCompletenessIssues => _items.Any(item => item.Level == BodyIssueLevel.Completeness);

    /// <summary>A body is unusable past this many problems; the rest would only be noise.</summary>
    public const int Limit = 200;

    public void Structure(string path, string code, string message) => Add(new BodyIssue(BodyIssueLevel.Structure, path, code, message));

    public void Incomplete(string path, string code, string message) => Add(new BodyIssue(BodyIssueLevel.Completeness, path, code, message));

    private void Add(BodyIssue issue)
    {
        if (_items.Count < Limit) _items.Add(issue);
    }
}
