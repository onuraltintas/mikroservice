// ADR-003 B4c: Koçluk's old curriculum copy, kept only for the tests. The curriculum service owns the curriculum; tests build
// theirs with these familiar types in a TestCatalog (and, for migrations of old schemas, in the old tables via LegacyRows).
namespace Coaching.Domain.Entities;

// A portion belongs to one reviewed duration version. Existing tasks retain
// their original estimate and allocated minutes when a new version is published.
public sealed class StudyCatalogTopicOutcomeShare
{
    public Guid TopicId { get; private set; }
    public Guid OutcomeId { get; private set; }
    public Guid EstimateId { get; private set; }
    public int LearningMinutes { get; private set; }
    public int PracticeMinutes { get; private set; }
    public int CheckMinutes { get; private set; }
    public int TotalMinutes => LearningMinutes + PracticeMinutes + CheckMinutes;
    public string ScopeDescription { get; private set; } = "";
    private StudyCatalogTopicOutcomeShare() { }

    public static StudyCatalogTopicOutcomeShare Create(Guid topic, OutcomeDurationEstimate estimate,
        int learning, int practice, int check, string scope)
    {
        ArgumentNullException.ThrowIfNull(estimate);
        if (topic == Guid.Empty || learning < 0 || practice < 0 || check < 0
            || (long)learning + practice + check is < 1 or > StudyLimits.MaxTopicMinutes)
            throw new ArgumentException("Konu kapsamının süre paylarını kontrol edin.");
        return new() { TopicId = topic, OutcomeId = estimate.OutcomeId, EstimateId = estimate.Id,
            LearningMinutes = learning, PracticeMinutes = practice, CheckMinutes = check,
            ScopeDescription = StudyCatalogText.Require(scope, 2000) };
    }
}
