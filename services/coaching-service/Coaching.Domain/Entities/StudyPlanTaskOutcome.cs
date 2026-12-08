namespace Coaching.Domain.Entities;


public sealed class StudyPlanTaskOutcome
{
    public Guid TaskId { get; private set; }
    public Guid OutcomeId { get; private set; }
    public Guid EstimateId { get; private set; }
    public int AllocatedMinutes { get; private set; }
    public string Origin { get; private set; } = "";
    public string? CodeSnapshot { get; private set; }
    public string? NameSnapshot { get; private set; }
    public void CaptureText(string code, string name)
    {
        if (CodeSnapshot is not null && NameSnapshot is not null) return;
        var validCode = StudyCatalogText.Require(code, 100); var validName = StudyCatalogText.Require(name, 2000);
        CodeSnapshot = validCode; NameSnapshot = validName;
    }
    private StudyPlanTaskOutcome() { }
    public static StudyPlanTaskOutcome Create(Guid task, Guid outcome, Guid estimate, int minutes, string origin)
    {
        if (task == Guid.Empty || outcome == Guid.Empty || estimate == Guid.Empty || minutes is < 1 or > StudyLimits.MaxDayMinutes
            || origin is not ("Catalog" or "StudentOverride")) throw new ArgumentException("Plan kazanım süresi geçersiz.");
        return new() { TaskId = task, OutcomeId = outcome, EstimateId = estimate, AllocatedMinutes = minutes, Origin = origin };
    }

    /// <summary>Paket H5: the same allocation (outcome, estimate, origin and text) on another task, with the given minutes.</summary>
    public StudyPlanTaskOutcome CopyTo(Guid task, int minutes)
    {
        var copy = Create(task, OutcomeId, EstimateId, minutes, Origin);
        copy.CodeSnapshot = CodeSnapshot; copy.NameSnapshot = NameSnapshot;
        return copy;
    }

    /// <summary>Paket H5: a split task keeps <paramref name="keep"/> minutes of this allocation; the rest moves to the second half.</summary>
    public StudyPlanTaskOutcome SplitTo(Guid task, int keep)
    {
        if (task == TaskId || keep < 1 || keep >= AllocatedMinutes) throw new ArgumentException("Plan kazanım süresi geçersiz.");
        var rest = CopyTo(task, AllocatedMinutes - keep);
        AllocatedMinutes = keep;
        return rest;
    }
}
