namespace Learning.Domain;

/// <summary>
/// What a student may study (ADR-004 4): the union of every entitlement they hold, from any source. Entitlement keys come
/// from billing: learning.okul-5 … learning.okul-12, learning.lgs, learning.yks-tyt, learning.yks-ayt, learning.ydt,
/// learning.kurum-icerigi.
/// </summary>
public sealed record LearningAccessScope(bool Everything, IReadOnlySet<string> Exams, IReadOnlySet<int> Grades, bool InstitutionContent)
{
    /// <summary>The central exams; a lesson of one of them needs that exam's entitlement, not a grade's.</summary>
    public static readonly IReadOnlySet<string> CentralExams = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "LGS", "TYT", "AYT", "YDT" };

    public static LearningAccessScope All { get; } = new(true, new HashSet<string>(), new HashSet<int>(), true);
    public static LearningAccessScope None { get; } = new(false, new HashSet<string>(), new HashSet<int>(), false);

    public bool IsEmpty => !Everything && Exams.Count == 0 && Grades.Count == 0 && !InstitutionContent;

    public static LearningAccessScope FromEntitlements(IEnumerable<string> keys)
    {
        var exams = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var grades = new HashSet<int>();
        var institution = false;
        foreach (var key in keys.Select(key => key.Trim().ToLowerInvariant()))
        {
            switch (key)
            {
                case "learning.lgs": exams.Add("LGS"); break;
                case "learning.yks-tyt": exams.Add("TYT"); break;
                case "learning.yks-ayt": exams.Add("AYT"); break;
                case "learning.ydt": exams.Add("YDT"); break;
                case "learning.kurum-icerigi": institution = true; break;
                default:
                    if (key.StartsWith("learning.okul-", StringComparison.Ordinal)
                        && int.TryParse(key["learning.okul-".Length..], out var grade) && grade is >= 1 and <= 12)
                        grades.Add(grade);
                    break;
            }
        }
        return new LearningAccessScope(false, exams, grades, institution);
    }

    public bool AllowsLesson(string? examCode, int? grade)
    {
        if (Everything) return true;
        if (!string.IsNullOrWhiteSpace(examCode) && CentralExams.Contains(examCode))
            return Exams.Contains(examCode);
        return grade is { } number && Grades.Contains(number);
    }
}
