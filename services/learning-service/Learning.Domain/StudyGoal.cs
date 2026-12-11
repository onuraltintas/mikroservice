namespace Learning.Domain;

/// <summary>
/// 11.12.2026: what the student studies for (the sign-up's first step, changed on Profilim). The panel puts the lessons
/// of this goal first; it does not limit what the student may open.
/// </summary>
public sealed class StudyGoal
{
    /// <summary>Ortaokul ve LGS, Lise ve YKS, Yabancı dil, Öğretmen adayı (AGS ve ÖABT).</summary>
    public static readonly IReadOnlySet<string> Stages = new HashSet<string> { "lgs", "yks", "dil", "ogretmen" };

    private StudyGoal() { }

    public Guid StudentId { get; private set; }
    public string Stage { get; private set; } = string.Empty;
    public DateTime UpdatedAt { get; private set; }

    public static StudyGoal Create(Guid studentId, string stage, DateTime now) => new() { StudentId = studentId, Stage = stage, UpdatedAt = now };

    public void Change(string stage, DateTime now) { Stage = stage; UpdatedAt = now; }
}
