namespace Learning.Application;

/// <summary>
/// ADR-004 L5.1: how well the student does on one outcome (kazanım), from every scored answer of their submitted tests.
/// <paramref name="Level"/>: Mastered (%80 and over), Developing (%60–79), Gap (under %60), TooFew (fewer than 3 answers).
/// </summary>
public sealed record OutcomeMastery(Guid OutcomeId, string Code, string Name, Guid? TopicId, string TopicName, string LessonName, int Answered,
    double Percent, string Level, DateTime LastAnsweredAt);

/// <summary>ADR-004 L5.3: the upper–lower group discrimination index of a question (27% groups by test score).</summary>
public sealed record ItemDiscrimination(Guid ContentId, int Answered, int GroupSize, double? Upper, double? Lower, double? Index, string Label);

public interface IMastery
{
    Task<IReadOnlyList<OutcomeMastery>> OutcomesAsync(Guid studentId, CancellationToken cancellationToken);
    /// <summary>"Eksiklerim": the outcomes under %60 with at least three answers, weakest first.</summary>
    Task<IReadOnlyList<OutcomeMastery>> GapsAsync(Guid studentId, CancellationToken cancellationToken);
    Task<ItemDiscrimination> DiscriminationAsync(Guid contentId, CancellationToken cancellationToken);
}
