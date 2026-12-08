using Coaching.Domain.Entities;
using Coaching.Infrastructure.Data;
using EduPlatform.Shared.Curriculum;
using Microsoft.EntityFrameworkCore;
using Shared.Curriculum.Testing;

namespace Coaching.Curriculum.IntegrationTests;

/// <summary>
/// ADR-003 B3.3 (transition): Koçluk reads exams and their sessions from the curriculum service. Tests written against
/// Koçluk's own exam table seed it as before; <see cref="ExamsOf"/> copies it into the in-memory curriculum service at every
/// read, <see cref="SyncExamsFrom"/> once (ids, codes, names, active flags and sessions as they are). B4 removes Koçluk's table; the tests then seed the client only.
/// </summary>
public static class CurriculumMirror
{
    public static InMemoryCurriculumClient SyncExamsFrom(this InMemoryCurriculumClient curriculum, CoachingDbContext db)
    {
        var exams = db.Set<StudyCatalogExam>().AsNoTracking().Include(x => x.Sessions).ToList();
        curriculum.Exams.Clear();
        curriculum.ExamSessions.Clear();
        foreach (var exam in exams)
        {
            curriculum.Exams.Add(new CurriculumExam(exam.Id, exam.Code, exam.Name, exam.DisplayOrder, exam.IsActive));
            curriculum.ExamSessions.AddRange(exam.Sessions.Select(x =>
                new CurriculumExamSession(x.Id, exam.Id, exam.Code, x.Date, x.Label, x.ApplicationStart, x.ApplicationEnd)));
        }
        return curriculum;
    }

    /// <summary>
    /// ADR-003 B3.4 (transition): the programmes, lessons and their bundles (units, topics, YKS scopes) of Koçluk's catalog copy,
    /// with the exams and sessions, and (B3.4c) their approved links, outcomes, programmes, estimates and topic shares.
    /// </summary>
    public static InMemoryCurriculumClient SyncCatalogFrom(this InMemoryCurriculumClient curriculum, CoachingDbContext db)
    {
        curriculum.SyncExamsFrom(db);
        curriculum.Versions.Clear(); curriculum.Lessons.Clear(); curriculum.Bundles.Clear(); curriculum.Nodes.Clear();
        curriculum.Outcomes.Clear(); curriculum.Estimates.Clear();
        curriculum.Versions.AddRange(db.CurriculumVersions.AsNoTracking().ToList().Select(x => new CurriculumVersionInfo(x.Id, x.Code, x.Name,
            x.VersionLabel, x.ValidFromYear, x.ValidToYear, x.Source, x.SourceUrl, x.IsPublished)));
        var units = db.StudyCatalogUnits.AsNoTracking().ToList().ToLookup(x => x.LessonId);
        var topics = db.StudyCatalogTopics.AsNoTracking().ToList().ToLookup(x => x.LessonId);
        var scopes = db.Set<StudyCatalogYksScope>().AsNoTracking().ToList().ToLookup(x => x.TopicId);
        // B3.4: approved links, outcomes, programmes (bound to the lesson or of a linked outcome), estimates and topic shares.
        var links = db.Set<StudyCatalogTopicOutcome>().AsNoTracking().Where(x => x.IsApproved).ToList().ToLookup(x => x.TopicId);
        var outcomes = db.Set<StudyCatalogOutcome>().AsNoTracking().ToList();
        var outcomesById = outcomes.ToDictionary(x => x.Id);
        var outcomesByEdition = outcomes.ToLookup(x => x.EditionId);
        var editions = db.Set<OfficialCurriculumEdition>().AsNoTracking().ToList().ToDictionary(x => x.Id);
        var bindings = db.Set<OfficialCurriculumLessonBinding>().AsNoTracking().ToList().ToLookup(x => x.LessonId, x => x.EditionId);
        var estimates = db.Set<OutcomeDurationEstimate>().AsNoTracking().ToList().ToLookup(x => x.OutcomeId);
        var shares = db.Set<StudyCatalogTopicOutcomeShare>().AsNoTracking().ToList();
        var periods = db.Set<OfficialCurriculumTopic>().AsNoTracking().ToList().ToDictionary(x => x.Id, x => x.LessonPeriods);
        // Every outcome and estimate resolves by id (a plan's links may name ones no lesson links any more).
        var splitEstimates = shares.Select(x => x.EstimateId).ToHashSet();
        curriculum.Outcomes.AddRange(outcomes.Select(o => new CurriculumResolvedOutcome(o.Id, o.Code, o.Name, o.DisplayOrder, o.IsArchived)));
        curriculum.Estimates.AddRange(estimates.SelectMany(g => g).Select(e => new CurriculumResolvedEstimate(e.Id, e.OutcomeId, e.Number,
            e.LearningMinutes + e.PracticeMinutes + e.CheckMinutes, e.IsPublished, splitEstimates.Contains(e.Id))));
        foreach (var x in db.StudyCatalogLessons.AsNoTracking().ToList())
        {
            var lesson = new CurriculumLesson(x.Id, x.Name, x.GradeNumber, x.ExamCode, x.CurriculumVersionId, x.IsActive, x.SourceId);
            curriculum.Lessons.Add(lesson);
            var own = topics[x.Id].ToArray();
            // Nodes by id (the curriculum service's resolve): the lesson, its units and topics.
            curriculum.Nodes.Add(new CurriculumNode(x.Id, "lesson", null, x.Name, x.IsActive, x.Name, x.Id, x.GradeNumber, x.ExamCode, null));
            var unitNames = units[x.Id].ToDictionary(u => u.Id, u => u.Name);
            curriculum.Nodes.AddRange(units[x.Id].Select(u => new CurriculumNode(u.Id, "unit", null, u.Name, u.IsActive, $"{x.Name} / {u.Name}", x.Id,
                x.GradeNumber, x.ExamCode, null)));
            curriculum.Nodes.AddRange(own.Select(t => new CurriculumNode(t.Id, "topic", null, t.Name, t.IsActive,
                $"{x.Name} / {unitNames.GetValueOrDefault(t.UnitId)} / {t.Name}", x.Id, x.GradeNumber, x.ExamCode, null)));
            var ownLinks = own.SelectMany(t => links[t.Id]).Where(l => outcomesById.ContainsKey(l.OutcomeId)).ToArray();
            var bound = bindings[x.Id].ToHashSet();
            var bundleOutcomes = bound.SelectMany(e => outcomesByEdition[e]).Concat(ownLinks.Select(l => outcomesById[l.OutcomeId]))
                .DistinctBy(o => o.Id).ToArray();
            var bundleEstimates = bundleOutcomes.SelectMany(o => estimates[o.Id]).ToArray();
            var estimateIds = bundleEstimates.Select(e => e.Id).ToHashSet();
            var topicIds = own.Select(t => t.Id).ToHashSet();
            curriculum.Bundles[x.Id] = new CurriculumLessonBundle(lesson,
                units[x.Id].Select(u => new CurriculumBundleUnit(u.Id, u.Name, u.DisplayOrder, u.IsActive)).ToArray(),
                own.Select(t => new CurriculumBundleTopic(t.Id, t.UnitId, t.ParentId, t.Name, t.DisplayOrder, t.IsActive, t.EstimatedMinutes, t.YieldWeight)).ToArray(),
                bound.Concat(bundleOutcomes.Select(o => o.EditionId)).Distinct().Where(editions.ContainsKey).Select(e => editions[e])
                    .Select(e => new CurriculumBundleEdition(e.Id, e.Code, e.ExamCode, e.GradeNumber, e.SubjectName, e.AcademicYearStart, e.AcademicYearEnd,
                        bound.Contains(e.Id))).ToArray(),
                bundleOutcomes.Select(o => new CurriculumBundleOutcome(o.Id, o.EditionId, o.OfficialTopicId, null, o.Code, o.Name, o.DisplayOrder, o.IsArchived,
                    o.SourceKind, periods.GetValueOrDefault(o.OfficialTopicId))).ToArray(),
                ownLinks.Select(l => new CurriculumBundleLink(l.TopicId, l.OutcomeId)).ToArray(),
                own.SelectMany(t => scopes[t.Id]).Select(c => new CurriculumBundleYksScope(c.TopicId, c.ExamCode, c.ScoreType, c.TestCode, c.ForeignLanguage,
                    c.ExcludedOutcomeIds)).ToArray(),
                bundleEstimates.Select(e => new CurriculumBundleEstimate(e.Id, e.OutcomeId, e.Number, e.LearningMinutes, e.PracticeMinutes, e.CheckMinutes,
                    e.Method, e.Confidence, e.IsPublished)).ToArray(),
                shares.Where(h => topicIds.Contains(h.TopicId) || estimateIds.Contains(h.EstimateId)).Select(h => new CurriculumBundleShare(h.TopicId, h.OutcomeId,
                    h.EstimateId, h.LearningMinutes, h.PracticeMinutes, h.CheckMinutes, h.ScopeDescription)).ToArray(),
                0);
        }
        return curriculum;
    }

    /// <summary>Makes <paramref name="curriculum"/> read Koçluk's exams, sessions and catalog as they are at each call.</summary>
    public static InMemoryCurriculumClient Follow(InMemoryCurriculumClient curriculum, CoachingDbContext db)
    {
        curriculum.BeforeRead = () => curriculum.SyncCatalogFrom(db);
        return curriculum;
    }

    /// <summary>A client that reads Koçluk's exams, sessions and catalog as they are at each call (tests change them as they go).</summary>
    public static InMemoryCurriculumClient ExamsOf(CoachingDbContext db)
    {
        return Follow(new InMemoryCurriculumClient(), db);
    }
}
