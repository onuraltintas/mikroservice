namespace Curriculum.Domain;

/// <summary>One sitting of an exam: the net of each of its sections (doğru − yanlış/4, already rounded).</summary>
public sealed record ScoreSitting(string ExamCode, IReadOnlyDictionary<string, decimal> SectionNets);

/// <summary>A score type's estimate from the sittings given, or why ÖSYM / MEB would not compute it.</summary>
public sealed record ScoreResult(string ScoreType, string Name, string Group, int Year, bool Computed, decimal? Score, decimal? Low, decimal? High,
    int? Rank, int? RankHigh, int? RankLow, decimal? Percentile, decimal? Margin, decimal ScaleMin, decimal ScaleMax, bool UsedDiplomaGrade,
    decimal MinimumRawScore, IReadOnlyList<RawScoreCondition> FailedConditions, int Sittings);

/// <summary>
/// The score of a score type from practice sittings (moved from Koçluk's score estimate, ADR-003 B2, 07.12.2026):
/// score = base + Σ coefficient × average section net (+ diploma weight × OBP for YKS), clamped to the official scale.
/// The range covers the spread of the sittings (at least ±2 %) and the model's own ± (LGS, MEB-AGS); the rank is read
/// between the rows of the model's table. A score type whose minimum ham puan condition fails is not computed
/// (2026 YKS Kılavuzu Tablo 1D; 2026 MEB-AGS Kılavuzu 3.10).
/// </summary>
public static class ScoreCalculator
{
    public static ScoreResult Calculate(ScoreModel model, IReadOnlyList<ScoreSitting> sittings, decimal? diplomaGrade)
    {
        var type = ScoreModelRules.Get(model.ScoreType);
        if (diplomaGrade is < 50 or > 100) throw Rule.Invalid("Targets.ScoreInvalid", "Diploma notu 50–100 arasında olmalıdır.");
        var byExam = new Dictionary<string, ScoreSitting[]>(StringComparer.Ordinal);
        foreach (var exam in type.Exams)
        {
            var rows = sittings.Where(x => x.ExamCode == exam).ToArray();
            if (rows.Length == 0) throw Rule.Invalid("Targets.ScoreInvalid", $"{type.Name} için {exam} denemesi gerekir.");
            var format = ExamFormats.Find(exam)!;
            if (rows.Any(row => row.SectionNets.Keys.Any(code => format.Sections.All(section => section.Code != code))
                    || row.SectionNets.Any(net => net.Value < -format.Sections.Single(x => x.Code == net.Key).QuestionCount
                        || net.Value > format.Sections.Single(x => x.Code == net.Key).QuestionCount)))
                throw Rule.Invalid("Targets.ScoreInvalid", $"{format.Name}: bölüm kodlarını ve netleri kontrol edin.");
            byExam[exam] = rows;
        }

        var sittingCount = type.Exams.Min(exam => byExam[exam].Length);
        var failed = MinRawScoreRules.Failed(type.Code, test => byExam[test.Exam].Average(x => MinRawScoreRules.Raw(test, x.SectionNets)));
        if (failed.Count > 0)
            return new(type.Code, type.Name, type.Group, model.Year, false, null, null, null, null, null, null, null, null, type.MinScore, type.MaxScore,
                false, MinRawScoreRules.MinimumFor(type.Code), failed, sittingCount);

        var coefficients = model.Coefficients();
        decimal Contribution(ScoreSitting sitting) => sitting.SectionNets.Sum(net =>
            net.Value * coefficients.Single(x => x.Exam == sitting.ExamCode && x.Section == net.Key).Coefficient);
        var parts = type.Exams.Select(exam => byExam[exam].Select(Contribution).ToArray()).ToArray();
        var usesDiploma = type.UsesDiplomaGrade && diplomaGrade is not null;
        var diploma = usesDiploma ? model.DiplomaWeight * diplomaGrade!.Value * 5 : 0;
        var score = Clamp(model.BaseScore + parts.Sum(x => x.Average()) + diploma, type);
        var margin = model.Margin(score);
        var low = Clamp(Math.Min(Math.Min(model.BaseScore + parts.Sum(x => x.Min()) + diploma, score * 0.98m), score - margin), type);
        var high = Clamp(Math.Max(Math.Max(model.BaseScore + parts.Sum(x => x.Max()) + diploma, score * 1.02m), score + margin), type);
        var (rank, percentile) = model.HasRanks ? model.RankOf(score) : ((int?)null, (decimal?)null);
        return new(type.Code, type.Name, type.Group, model.Year, true, score, low, high, rank, model.HasRanks ? model.RankOf(high).Rank : null,
            model.HasRanks ? model.RankOf(low).Rank : null, percentile, model.UncertaintyShare > 0 ? margin : null, type.MinScore, type.MaxScore,
            usesDiploma, MinRawScoreRules.MinimumFor(type.Code), [], sittingCount);
    }

    private static decimal Clamp(decimal value, ScoreTypeDefinition type) =>
        Math.Round(Math.Clamp(value, type.MinScore, type.MaxScore), 2, MidpointRounding.AwayFromZero);
}
