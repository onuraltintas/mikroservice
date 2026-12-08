using EduPlatform.Shared.Curriculum;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Coaching.Application.Interfaces;
using Coaching.Domain;
using Coaching.Domain.Entities;
using Coaching.Infrastructure.Data;
using EduPlatform.Shared.Kernel.Exceptions;
using Microsoft.EntityFrameworkCore;

namespace Coaching.Infrastructure.Management;

/// <summary>
/// Paket B (05.11.2026): Rank, RankBest and RankWorst are null when the model has no score-to-rank table (LGS and MEB-AGS:
/// MEB and ÖSYM publish none). Group (LGS, YKS, MEB-AGS), Label, Margin (the model's own ± points; null for YKS) and the
/// scale are additive.
/// </summary>
public sealed record ScoreTypeEstimate(string ScoreType, string Name, int ModelYear, decimal Score, decimal ScoreLow, decimal ScoreHigh,
    int? Rank, int? RankBest, int? RankWorst, decimal? Percentile, int ExamsUsed, DateTime LastExamDate, bool IncludesDiplomaGrade)
{
    public string Group { get; init; } = "YKS";
    public string Label { get; init; } = ScoreLabels.Approximate;
    public decimal? Margin { get; init; }
    public decimal ScaleMin { get; init; }
    public decimal ScaleMax { get; init; }
}

/// <summary>Paket B: the labels every view shows next to a score.</summary>
public static class ScoreLabels
{
    public const string Approximate = "Yaklaşık tahmin";
    /// <summary>YDS and YÖKDİL: the official calculation itself, applied to practice exams.</summary>
    public const string PracticeExact = "Deneme sonucuna göre";
}
public sealed record ScoreTargetGap(string TargetName, string ScoreType, decimal? TargetScore, int? TargetRank, decimal? TargetPercentile,
    decimal? ScoreGap, decimal? NetGap, int? RankGap, bool Reached)
{
    /// <summary>01.11.2026: "minRawScore" when the target's score type is not computed (see ScoreEstimate.NotComputed).</summary>
    public string? NotComputedReason { get; init; }
    /// <summary>
    /// Review 06.11.2026: "reached", "borderline" or "below" (null without an estimate). For a model with its own ± (LGS,
    /// MEB-AGS) the estimate's range decides: reached only when its low end reaches the taban, borderline when the taban lies
    /// inside the range. Without a margin (YKS) reached / below as before.
    /// </summary>
    public string? Status { get; init; }
    /// <summary>The estimate's model ± (null for YKS).</summary>
    public decimal? Margin { get; init; }
    /// <summary>
    /// Paket C (#4): "school", "program" or "score" (a target score without a school or programme). For "score" TargetScore is
    /// the student's own target score and TargetName the score type's name.
    /// </summary>
    public string Kind { get; init; } = "program";
    /// <summary>Paket C (#4): the year of the school's or programme's taban puanı, when known.</summary>
    public int? ScoreYear { get; init; }
    /// <summary>Paket C (#4): true when the taban is the student's own target score (a programme without a published taban).</summary>
    public bool OwnTargetScore { get; init; }
    /// <summary>
    /// KocApp uyumu (22.11.2026): the ÖSYM programme code of a target programme. YÖK Atlas has no stable page address per
    /// programme, so the views show the code to search with in YÖK Atlas's "Program Kodu" field.
    /// </summary>
    public string? ProgramCode { get; init; }
}
public sealed record ScoreEstimate(IReadOnlyList<ScoreTypeEstimate> Estimates, ScoreTargetGap? Target, string? Notice)
{
    /// <summary>KM1: YDS and YÖKDİL scores (correct answers out of 100), one per practice scope.</summary>
    public IReadOnlyList<LanguageScoreEstimate> LanguageScores { get; init; } = [];
    /// <summary>KM1: for AGS, YDS and YÖKDİL students, the exam date they work towards (own date, chosen session or next session).</summary>
    public ScoreTargetExam? TargetExam { get; init; }
    /// <summary>01.11.2026: score types ÖSYM would not compute (NotComputedReason "minRawScore"); they have no score or rank.</summary>
    public IReadOnlyList<ScoreTypeNotComputed> NotComputed { get; init; } = [];
    /// <summary>
    /// Paket B (05.11.2026): the one score the student works towards — the target school's or programme's score type, else
    /// the purpose's (LGS; the YKS primary score type; MEB-AGS P2 of the ÖABT field or P1; YDS; the YÖKDİL field). Null when
    /// the student has no exam purpose. Score is null until there is a practice exam (or when it is not computed).
    /// </summary>
    public ScoreGoalEstimate? Goal { get; init; }
    /// <summary>
    /// Paket C (#4): every target score the student set without a school or programme (YKS: TYT and the field's score type).
    /// Target is the main one of them (the field's, else the only one). Empty for a school or programme target.
    /// </summary>
    public IReadOnlyList<ScoreTargetGap> ScoreTargets { get; init; } = [];
}

/// <summary>Paket B: what the home goal card needs about the student's own score (see ScoreEstimate.Goal).</summary>
public sealed record ScoreGoalEstimate(string ScoreType, string Name, string Group, decimal? Score, decimal? ScoreLow, decimal? ScoreHigh,
    decimal? Margin, decimal ScaleMax, string Label, bool Exact, string? Level, string? NotComputedReason)
{
    /// <summary>
    /// Review 06.11.2026: why Score is null — "noModel" (no score model uploaded for this type), "noExam" (no practice exam of
    /// it), "missingExam" (some of its practice exams are missing, see MissingExams, e.g. the ÖABT for P2) or "notComputed"
    /// (the minimum raw score rule, see NotComputedReason). Null when there is a score.
    /// </summary>
    public string? Reason { get; init; }
    /// <summary>Names of the practice exams still missing for the score ("ÖABT, İlköğretim Matematik", "AYT, Sayısal").</summary>
    public IReadOnlyList<string> MissingExams { get; init; } = [];
}
/// <summary>01.11.2026: a score type with a model and practice exams that ÖSYM does not compute, and the conditions that fail.</summary>
public sealed record ScoreTypeNotComputed(string ScoreType, string Name, int ModelYear, string NotComputedReason,
    IReadOnlyList<RawScoreCondition> FailedConditions, int ExamsUsed, DateTime LastExamDate)
{
    /// <summary>Paket B: the ham puan each failing test needs — 0,5 (YKS) or 1 net (MEB-AGS).</summary>
    public decimal MinimumRawScore { get; init; } = MinRawScoreRules.Minimum;
    public string Group { get; init; } = "YKS";
}
/// <summary>KM1 + Paket B: Level is the YDS level (A–E, null below 50 and for YÖKDİL); Exact: the official rule itself.</summary>
public sealed record LanguageScoreEstimate(string ExamCode, string Name, decimal Score, decimal ScoreLow, decimal ScoreHigh, int ExamsUsed, DateTime LastExamDate)
{
    public string? Level { get; init; }
    public string Label { get; init; } = ScoreLabels.PracticeExact;
    public bool Exact { get; init; } = true;
    public decimal ScaleMax { get; init; } = 100;
}
public sealed record ScoreTargetExam(string Name, DateOnly Date, int DaysLeft, string Source);

/// <summary>
/// Roadmap O5: LGS and YKS score and rank estimates; Paket B (05.11.2026) adds MEB-AGS (P1, P2, P2-16, P2-17), the LGS
/// model without a rank table, YDS levels and the student's goal score. A student's estimate uses the average of their last
/// three practice exams per exam scope; the range runs from the weakest to the strongest of those exams (at least ±2%).
/// ADR-003 B3.2: the yearly score models, the score itself and the target catalog belong to the curriculum service; Koçluk
/// sends the practice exams' section nets and reads the score, range, rank or the reason it is not computed.
/// </summary>
public sealed class CoachingScoreEstimateService(CoachingDbContext db, ICoachingIdentityAuthorizationClient authorization, TimeProvider clock,
    ICurriculumClient curriculum)
{
    private const int ExamsPerScope = 3;

    public async Task<ScoreEstimate> EstimateAsync(Guid viewer, Guid studentId, decimal? diplomaGrade, CancellationToken ct)
    {
        if (diplomaGrade is < 50 or > 100) throw new ArgumentException("Diploma notu 50 ile 100 arasında olmalıdır.");
        if (viewer == Guid.Empty || studentId == Guid.Empty || !(await authorization.AuthorizeStudentReadAsync(viewer, [studentId], ct)).Contains(studentId))
            throw new BusinessRuleException("Authorization.Forbidden", "Bu öğrencinin puan tahminini görme yetkiniz yok.");
        // Paket C (#3): the diploma grade the student saved in the first-login wizard counts unless the caller sends one.
        diplomaGrade ??= await db.CoachingStudentProfiles.AsNoTracking().Where(x => x.UserId == studentId).Select(x => x.DiplomaGrade).FirstOrDefaultAsync(ct);

        // ADR-003 B3.2: the latest model of each score type, from the curriculum service.
        var models = (await curriculum.ListScoreModelsAsync(ct))
            .GroupBy(x => x.ScoreType).Select(x => x.OrderByDescending(y => y.Year).First()).ToDictionary(x => x.ScoreType);
        var context = await db.StudentLearningContexts.AsNoTracking().Where(x => x.StudentUserId == studentId)
            .Select(x => new { x.Purpose, x.TargetExamDate, x.TargetExamSessionId, x.PrimaryScoreType }).SingleOrDefaultAsync(ct);
        var purpose = context?.Purpose;
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(clock.GetUtcNow().UtcDateTime, CoachingTime.Turkey));
        ScoreTargetExam? targetExam = null;
        if (purpose is LearningPurpose.Ags or LearningPurpose.Yds or LearningPurpose.Yokdil)
        {
            // G2 (#40): a year-only target counts down to its estimated date, never to an earlier year's session.
            var target = await StudyPlanning.CoachingExamSessions.ForStudentAsync(db, studentId, [LearningPurposes.CatalogExamCode(purpose.Value)!], today, ct);
            targetExam = target is null ? null : new(target.Name, target.Date, target.Date.DayNumber - today.DayNumber, target.Source);
        }
        if (models.Count == 0 && purpose is not (LearningPurpose.Ags or LearningPurpose.Yds or LearningPurpose.Yokdil))
        {
            var (bare, bareScores) = await TargetAsync(studentId, [], [], models, purpose, context?.PrimaryScoreType, ct);
            return new([], bare, "Puan tahmini verisi henüz yüklenmedi.")
                { Goal = Goal(GoalScoreType(purpose, context?.PrimaryScoreType, bare), [], [], [], [], []), ScoreTargets = bareScores };
        }

        // K4 (31.10.2026): exams dated in the future do not count, and a student's own copy of a deneme that their institution
        // or teacher recorded on the same Türkiye day for the same scope is a duplicate.
        var now = clock.GetUtcNow().UtcDateTime;
        var rows = await (from result in db.ExamResults.AsNoTracking()
                          join exam in db.Exams.AsNoTracking() on result.ExamId equals exam.Id
                          where result.StudentId == studentId && result.PracticeExamJson != null && exam.ExamDate <= now
                          select new { exam.ExamDate, SelfReported = exam.StudentOwnerId != null, result.PracticeExamJson }).ToListAsync(ct);
        var parsed = rows.Select(x => (x.ExamDate, x.SelfReported, Day: DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(x.ExamDate, DateTimeKind.Utc), CoachingTime.Turkey)),
            Summary: PracticeExamRules.Summarize(System.Text.Json.JsonSerializer.Deserialize<PracticeExamInput>(x.PracticeExamJson!)!))).ToArray();
        var recorded = parsed.Where(x => !x.SelfReported).Select(x => (x.Summary.ExamCode, x.Day)).ToHashSet();
        var exams = parsed.Where(x => !x.SelfReported || !recorded.Contains((x.Summary.ExamCode, x.Day)))
            .Select(x => (x.ExamDate, x.Summary))
            .GroupBy(x => x.Summary.ExamCode)
            .ToDictionary(x => x.Key, x => x.OrderByDescending(y => y.ExamDate).Take(ExamsPerScope).ToArray());

        // KM1: YDS and YÖKDİL need no model: the average of the last three scores, from the weakest to the strongest.
        var language = exams.Where(x => LanguageScoreRules.IsLanguageExam(x.Key)).OrderBy(x => x.Key, StringComparer.Ordinal).Select(group =>
        {
            var scores = group.Value.Select(x => LanguageScoreRules.Score(x.Summary)).ToArray();
            var score = decimal.Round(scores.Average(), 2, MidpointRounding.AwayFromZero);
            // Paket B: YDS has a level scale (A–E); the score itself is ÖSYM's own rule, so the label says "Deneme sonucuna göre".
            return new LanguageScoreEstimate(group.Key, group.Value[0].Summary.Name, score, scores.Min(), scores.Max(), scores.Length, group.Value[0].ExamDate)
                { Level = group.Key == "YDS_EN" ? LanguageScoreRules.YdsLevel(score) : null };
        }).ToArray();
        var estimates = new List<ScoreTypeEstimate>();
        var notComputed = new List<ScoreTypeNotComputed>();
        foreach (var type in ScoreModelRules.Types)
        {
            if (!models.TryGetValue(type.Code, out var model) || type.Exams.Any(exam => !exams.ContainsKey(exam))) continue;
            // 01.11.2026: ÖSYM computes the score type only with 0,5 ham puan in one of its tests (2026 YKS Kılavuzu, Tablo 1D).
            // The estimate averages the last exams, so the condition is read on each test's average ham puan over the same exams.
            // Paket B: MEB-AGS computes a test's standard score only with 1 net in it (2026 MEB-AGS Kılavuzu 3.10), read the same way.
            // The curriculum service computes the score type from the same sittings: ÖSYM's 0,5 ham puan rule (2026 YKS Kılavuzu,
            // Tablo 1D) and MEB-AGS's 1 net rule (2026 MEB-AGS Kılavuzu 3.10) on the average of the last exams, the range (the
            // sittings' spread, at least ±2 %, and the model's own ± for LGS and MEB-AGS) and the rank.
            var sittings = type.Exams.SelectMany(exam => exams[exam].Select(x => new CurriculumScoreSitting(exam,
                x.Summary.Sections.Select(section => new CurriculumScoreSectionNet(section.SectionCode, section.Net)).ToArray()))).ToArray();
            var result = await curriculum.ScoreAsync(new(type.Code, sittings, type.UsesDiplomaGrade ? diplomaGrade : null, model.Year), ct);
            if (result is null) continue;
            var examsUsed = type.Exams.Min(exam => exams[exam].Length);
            var lastExam = type.Exams.Max(exam => exams[exam][0].ExamDate);
            if (!result.Computed)
            {
                notComputed.Add(new(type.Code, type.Name, result.Year, MinRawScoreRules.Reason,
                    result.FailedConditions.Select(c => new RawScoreCondition(c.AnyOf.Select(v => new RawScoreValue(v.Code, v.Name, v.RawScore)).ToArray())).ToArray(),
                    examsUsed, lastExam) { MinimumRawScore = result.MinimumRawScore, Group = type.Group });
                continue;
            }
            estimates.Add(new(type.Code, type.Name, result.Year, result.Score!.Value, result.Low!.Value, result.High!.Value, result.Rank, result.RankHigh,
                result.RankLow, result.Percentile, examsUsed, lastExam, result.UsedDiplomaGrade)
                { Group = type.Group, Margin = result.Margin, ScaleMin = result.ScaleMin, ScaleMax = result.ScaleMax });
        }
        var (goalTarget, scoreTargets) = await TargetAsync(studentId, estimates, language, models, purpose, context?.PrimaryScoreType, ct);
        ScoreTargetGap? Mark(ScoreTargetGap? gap) => gap is not null && notComputed.Any(x => x.ScoreType == gap.ScoreType) ? gap with { NotComputedReason = MinRawScoreRules.Reason } : gap;
        goalTarget = Mark(goalTarget);
        scoreTargets = scoreTargets.Select(x => Mark(x)!).ToArray();
        var hasAgsModel = models.Values.Any(x => ScoreModelRules.Get(x.ScoreType).Group == ScoreModelRules.MebAgs);
        var notice = estimates.Count > 0 || notComputed.Count > 0 || language.Length > 0 ? null
            : purpose == LearningPurpose.Ags && !hasAgsModel ? "AGS ve ÖABT için puan tahmini henüz yok. Netlerini Denemeler bölümünden izleyebilirsin."
            : purpose == LearningPurpose.Ags ? "Puan tahmini için bir AGS denemesini ders ders gir; P2 puanı için ÖABT denemesi de gerekir."
            : purpose is LearningPurpose.Yds or LearningPurpose.Yokdil ? "Puanını görmek için bir YDS ya da YÖKDİL denemesini gir."
            : models.Count == 0 ? "Puan tahmini verisi henüz yüklenmedi."
            // Paket F #33: the notice names only the student's own exam.
            : purpose == LearningPurpose.Lgs ? "Tahmin için en az bir LGS denemesini ders ders gir."
            : purpose == LearningPurpose.Yks ? "Tahmin için en az bir YKS denemesini ders ders gir."
            : "Tahmin için en az bir denemeyi ders ders gir.";
        var goal = Goal(GoalScoreType(purpose, context?.PrimaryScoreType, goalTarget), estimates, notComputed, language, models.Keys.ToArray(), exams.Keys.ToArray());
        return new(estimates, goalTarget, notice) { LanguageScores = language, TargetExam = targetExam, NotComputed = notComputed, Goal = goal, ScoreTargets = scoreTargets };
    }

    /// <summary>Paket B: the score type (or YDS / YÖKDİL practice scope) the student works towards; null without an exam purpose.</summary>
    private static string? GoalScoreType(LearningPurpose? purpose, string? primaryScoreType, ScoreTargetGap? target) =>
        target?.ScoreType ?? purpose switch
        {
            LearningPurpose.Lgs => "LGS",
            LearningPurpose.Yks => ScoreModelRules.Normalize(primaryScoreType),
            LearningPurpose.Ags => ScoreModelRules.AgsTarget(primaryScoreType),
            LearningPurpose.Yds => "YDS_EN",
            LearningPurpose.Yokdil => primaryScoreType,
            _ => null
        };

    private static ScoreGoalEstimate? Goal(string? code, IReadOnlyList<ScoreTypeEstimate> estimates, IReadOnlyList<ScoreTypeNotComputed> notComputed,
        IReadOnlyList<LanguageScoreEstimate> language, IReadOnlyCollection<string> modelTypes, IReadOnlyCollection<string> examCodes)
    {
        if (code is null) return null;
        if (LanguageScoreRules.IsLanguageExam(code))
        {
            var scope = PracticeExamRules.Profiles.SingleOrDefault(x => x.Code == code);
            if (scope is null) return null;
            var item = language.SingleOrDefault(x => x.ExamCode == code);
            return new(code, scope.Name, code == "YDS_EN" ? "YDS" : "YÖKDİL", item?.Score, item?.ScoreLow, item?.ScoreHigh, null, 100,
                ScoreLabels.PracticeExact, true, item?.Level, null) { Reason = item is null ? "noExam" : null };
        }
        var type = ScoreModelRules.Types.SingleOrDefault(x => x.Code == code);
        if (type is null) return null;
        var estimate = estimates.SingleOrDefault(x => x.ScoreType == code);
        var notComputedHere = notComputed.Any(x => x.ScoreType == code);
        var missing = type.Exams.Where(exam => !examCodes.Contains(exam)).ToArray();
        var reason = estimate is not null ? null : notComputedHere ? "notComputed" : !modelTypes.Contains(code) ? "noModel"
            : missing.Length == type.Exams.Count ? "noExam" : "missingExam";
        return new(code, type.Name, type.Group, estimate?.Score, estimate?.ScoreLow, estimate?.ScoreHigh, estimate?.Margin, type.MaxScore,
            ScoreLabels.Approximate, false, null, notComputedHere ? MinRawScoreRules.Reason : null)
        {
            Reason = reason,
            MissingExams = reason == "missingExam" ? missing.Select(exam => PracticeExamRules.Profiles.Single(x => x.Code == exam).Name).ToArray() : []
        };
    }

    private async Task<(ScoreTargetGap? Main, IReadOnlyList<ScoreTargetGap> Scores)> TargetAsync(Guid studentId, IReadOnlyList<ScoreTypeEstimate> estimates,
        IReadOnlyList<LanguageScoreEstimate> language, IReadOnlyDictionary<string, CurriculumScoreModel> models, LearningPurpose? purpose, string? primaryScoreType,
        CancellationToken ct)
    {
        var goalId = await db.Set<StudentPrimaryGoal>().AsNoTracking().Where(x => x.StudentId == studentId).Select(x => (Guid?)x.GoalId).FirstOrDefaultAsync(ct);
        var goal = goalId is null ? null : await db.AcademicGoals.AsNoTracking().SingleOrDefaultAsync(x => x.Id == goalId, ct);
        // The target school or programme (B3.2b moves this read to the curriculum service with the other target reads).
        var entry = goal?.TargetSchoolId is { } schoolId
            ? await db.Set<TargetSchool>().AsNoTracking().Where(x => x.Id == schoolId)
                .Select(x => new TargetEntry(x.Name, "school", x.ScoreType, x.MinimumScore, x.Rank, x.Percentile, x.ScoreYear, null)).SingleOrDefaultAsync(ct)
            : goal?.TargetUniversityProgramId is { } programId
                ? await db.Set<TargetUniversityProgram>().AsNoTracking().Where(x => x.Id == programId)
                    .Select(x => new TargetEntry(x.UniversityName + ", " + x.Name, "program", x.ScoreType, x.MinimumScore, x.Rank, x.Percentile, x.ScoreYear,
                        x.ProgramCode)).SingleOrDefaultAsync(ct)
                : null;
        var own = goal?.ScoreTargets ?? [];
        if (entry is null)
        {
            // Paket C (#3): the student's own target scores, each in its score type.
            var scores = own.Select(x => TargetScoreType(x.ScoreType) is { } type ? ScoreGap(type, x.Score) : null).OfType<ScoreTargetGap>().ToArray();
            if (scores.Length == 0 && goal?.TargetScore is { } legacy && LegacyScoreType(goal, purpose, primaryScoreType) is { } legacyType)
                scores = [ScoreGap(legacyType, legacy)];
            return (scores.FirstOrDefault(x => x.ScoreType != "TYT") ?? scores.FirstOrDefault(), scores);
        }
        if (ScoreModelRules.Normalize(entry.ScoreType) is not { } scoreType) return (null, []);
        var name = entry.Name;
        var kind = entry.Kind;
        // Paket C (#3): a programme without a published taban uses the target score the student entered for it.
        var ownTaban = entry.MinimumScore is null ? own.FirstOrDefault(x => TargetScoreType(x.ScoreType) == scoreType)?.Score : null;
        var main = Gap(name, scoreType, entry.MinimumScore ?? ownTaban, entry.Rank, entry.Percentile, kind, entry.ScoreYear, ownTaban is not null);
        return (entry.ProgramCode is { Length: > 0 } code ? main with { ProgramCode = code } : main, []);

        ScoreTargetGap ScoreGap(string type, decimal wanted)
        {
            if (!LanguageScoreRules.IsLanguageExam(type)) return Gap(ScoreModelRules.Get(type).Name, type, wanted, null, null, "score", null, true);
            // YDS / YÖKDİL: ÖSYM's own rule, 1,25 points per correct answer; no ± and no rank.
            var title = PracticeExamRules.Profiles.Single(x => x.Code == type).Name;
            var score = language.SingleOrDefault(x => x.ExamCode == type);
            if (score is null) return new(title, type, wanted, null, null, null, null, null, false) { Kind = "score", OwnTargetScore = true };
            var gap = Math.Round(wanted - score.Score, 2, MidpointRounding.AwayFromZero);
            return new(title, type, wanted, null, null, gap, gap <= 0 ? 0m : Math.Round(gap / 1.25m, 1, MidpointRounding.AwayFromZero), null, gap <= 0)
                { Kind = "score", OwnTargetScore = true, Status = gap <= 0 ? "reached" : "below" };
        }

        ScoreTargetGap Gap(string name, string scoreType, decimal? taban, int? targetRank, decimal? targetPercentile, string kind, int? year, bool own)
        {
            var estimate = estimates.SingleOrDefault(x => x.ScoreType == scoreType);
            if (estimate is null) return new(name, scoreType, taban, targetRank, targetPercentile, null, null, null, false) { Kind = kind, ScoreYear = year, OwnTargetScore = own };
            var scoreGap = taban is { } minimum ? Math.Round(minimum - estimate.Score, 2, MidpointRounding.AwayFromZero) : (decimal?)null;
            var type = ScoreModelRules.Get(scoreType);
            var coefficients = models[scoreType].Coefficients;
            var questions = type.Exams.SelectMany(exam => PracticeExamRules.Profiles.Single(x => x.Code == exam).Sections
                .Select(section => (Count: section.QuestionCount, Coefficient: coefficients.Single(x => x.Exam == exam && x.Section == section.Code).Coefficient))).ToArray();
            var perNet = questions.Sum(x => x.Count * x.Coefficient) / questions.Sum(x => x.Count);
            decimal? netGap = scoreGap is null ? null : scoreGap > 0 && perNet > 0 ? Math.Round(scoreGap.Value / perNet, 1, MidpointRounding.AwayFromZero) : 0m;
            var rankGap = targetRank is { } wantedRank && estimate.Rank is { } rank ? rank - wantedRank : (int?)null;
            var reached = scoreGap is { } gap ? gap <= 0 : rankGap is <= 0;
            // Re-check 06.11.2026: without a score gap or a rank gap nothing can be said about the target.
            string? status = scoreGap is null && rankGap is null ? null : reached ? "reached" : "below";
            // Review 06.11.2026: an approximate model (LGS, MEB-AGS) reaches the taban only with its whole range; a taban inside the
            // range is "borderline". The range is the estimate card's (practice spread and the model's ±).
            if (estimate.Margin is > 0 && taban is { } value)
            {
                reached = estimate.ScoreLow >= value;
                status = reached ? "reached" : value <= estimate.ScoreHigh ? "borderline" : "below";
            }
            return new(name, scoreType, taban, targetRank, targetPercentile, scoreGap, netGap, rankGap, reached)
                { Status = status, Margin = estimate.Margin, Kind = kind, ScoreYear = year, OwnTargetScore = own };
        }
    }

    /// <summary>The target school or programme as the gap needs it.</summary>
    private sealed record TargetEntry(string Name, string Kind, string? ScoreType, decimal? MinimumScore, int? Rank, decimal? Percentile, int? ScoreYear,
        string? ProgramCode);

    /// <summary>Paket C (#3): a stored target score type (a model score type or a YDS / YÖKDİL practice scope); unknown values give null.</summary>
    private static string? TargetScoreType(string? stored) =>
        stored is null ? null : LanguageScoreRules.IsLanguageExam(stored) && PracticeExamRules.Profiles.Any(x => x.Code == stored) ? stored : ScoreModelRules.Normalize(stored);

    /// <summary>
    /// Paket C review: an older target score (no score type stored) counts only when its score type is certain from the exam
    /// purpose and it fits that type's scale: the goal's exam type is the purpose's, the purpose has one score type (YKS only
    /// when the student prepares for TYT alone; AGS not for Din Kültürü, which has P2-16 and P2-17), the score is within the
    /// scale and a stated scale equals it. Anything else (a Mock / Monthly goal, "TYT 400" on a SAY student) is ignored.
    /// </summary>
    private static string? LegacyScoreType(AcademicGoal goal, LearningPurpose? purpose, string? primaryScoreType)
    {
        var (examType, type) = purpose switch
        {
            LearningPurpose.Lgs => (Coaching.Domain.Enums.ExamType.LGS, "LGS"),
            LearningPurpose.Yks => (Coaching.Domain.Enums.ExamType.YKS, primaryScoreType == "TYT" ? "TYT" : null),
            LearningPurpose.Ags => (Coaching.Domain.Enums.ExamType.AGS, primaryScoreType == "OABT_DIN" ? null : ScoreModelRules.AgsTarget(primaryScoreType)),
            LearningPurpose.Yds => (Coaching.Domain.Enums.ExamType.YDS, "YDS_EN"),
            LearningPurpose.Yokdil => (Coaching.Domain.Enums.ExamType.YOKDIL, primaryScoreType),
            _ => ((Coaching.Domain.Enums.ExamType)0, (string?)null)
        };
        if (type is null || goal.TargetExamType != examType || goal.TargetScore is not { } score) return null;
        var max = LanguageScoreRules.IsLanguageExam(type) ? 100m : ScoreModelRules.Get(type).MaxScore;
        return score <= max && (goal.TargetMaxScore is null || goal.TargetMaxScore == max) ? type : null;
    }
}
