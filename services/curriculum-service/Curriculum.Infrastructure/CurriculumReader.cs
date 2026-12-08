using System.Data;
using Curriculum.Application;
using Microsoft.EntityFrameworkCore;

namespace Curriculum.Infrastructure;

public sealed class CurriculumReader(CurriculumDbContext db) : ICurriculumReader
{
    public const int MaxChangeSets = 100;

    public async Task<IReadOnlyList<ExamResponse>> ListExamsAsync(CancellationToken cancellationToken) =>
        await db.Exams.AsNoTracking().OrderBy(exam => exam.DisplayOrder).ThenBy(exam => exam.Code)
            .Select(exam => new ExamResponse(exam.Id, exam.Code, exam.Name, exam.DisplayOrder, exam.IsActive))
            .ToListAsync(cancellationToken);

    public async Task<OutcomeResolveResponse> ResolveOutcomesAsync(OutcomeResolveRequest request, CancellationToken cancellationToken)
    {
        var outcomeIds = (request.OutcomeIds ?? []).Distinct().Take(ICurriculumReader.MaxResolve).ToArray();
        var estimateIds = (request.EstimateIds ?? []).Distinct().Take(ICurriculumReader.MaxResolve).ToArray();
        IReadOnlyList<ResolvedOutcome> outcomes = outcomeIds.Length == 0 ? [] : await db.Outcomes.AsNoTracking().Where(outcome => outcomeIds.Contains(outcome.Id))
            .OrderBy(outcome => outcome.DisplayOrder).ThenBy(outcome => outcome.Code)
            .Select(outcome => new ResolvedOutcome(outcome.Id, outcome.Code, outcome.Name, outcome.DisplayOrder, outcome.IsArchived))
            .ToListAsync(cancellationToken);
        IReadOnlyList<ResolvedEstimate> estimates = estimateIds.Length == 0 ? [] : await db.DurationEstimates.AsNoTracking().Where(estimate => estimateIds.Contains(estimate.Id))
            .OrderBy(estimate => estimate.OutcomeId).ThenBy(estimate => estimate.Number)
            .Select(estimate => new ResolvedEstimate(estimate.Id, estimate.OutcomeId, estimate.Number,
                estimate.LearningMinutes + estimate.PracticeMinutes + estimate.CheckMinutes, estimate.IsPublished,
                db.TopicOutcomeShares.Any(share => share.EstimateId == estimate.Id)))
            .ToListAsync(cancellationToken);
        return new OutcomeResolveResponse(outcomes, estimates);
    }

    public async Task<IReadOnlyList<CurriculumVersionResponse>> ListVersionsAsync(CancellationToken cancellationToken) =>
        await db.Versions.AsNoTracking().OrderByDescending(version => version.ValidFromYear).ThenBy(version => version.Code)
            .Select(version => new CurriculumVersionResponse(version.Id, version.Code, version.Name, version.VersionLabel, version.ValidFromYear,
                version.ValidToYear, version.Source, version.SourceUrl, version.IsPublished))
            .ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<LessonResponse>> ListLessonsAsync(string? examCode, int? gradeNumber, CancellationToken cancellationToken)
    {
        var lessons = db.Lessons.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(examCode))
        {
            var code = examCode.Trim().ToUpperInvariant();
            lessons = lessons.Where(lesson => lesson.ExamCode == code);
        }

        if (gradeNumber.HasValue) lessons = lessons.Where(lesson => lesson.GradeNumber == gradeNumber);
        return await lessons.OrderBy(lesson => lesson.ExamCode).ThenBy(lesson => lesson.GradeNumber).ThenBy(lesson => lesson.Name)
            .Select(lesson => new LessonResponse(lesson.Id, lesson.Name, lesson.GradeNumber, lesson.ExamCode, lesson.CurriculumVersionId, lesson.IsActive, lesson.SourceId))
            .ToListAsync(cancellationToken);
    }

    public async Task<LessonTreeResponse?> GetLessonTreeAsync(Guid lessonId, CancellationToken cancellationToken)
    {
        var lesson = await db.Lessons.AsNoTracking().Where(item => item.Id == lessonId)
            .Select(item => new LessonResponse(item.Id, item.Name, item.GradeNumber, item.ExamCode, item.CurriculumVersionId, item.IsActive, item.SourceId))
            .FirstOrDefaultAsync(cancellationToken);
        if (lesson is null) return null;

        var units = await db.Units.AsNoTracking().Where(unit => unit.LessonId == lessonId).ToListAsync(cancellationToken);
        var topics = await db.Topics.AsNoTracking().Where(topic => topic.LessonId == lessonId).ToListAsync(cancellationToken);
        var children = topics.Where(topic => topic.ParentId.HasValue).ToLookup(topic => topic.ParentId!.Value);

        TopicNode Node(Domain.CurriculumTopic topic) => new(topic.Id, topic.Name, topic.DisplayOrder, topic.IsActive,
            children[topic.Id].OrderBy(child => child.DisplayOrder ?? int.MaxValue).ThenBy(child => child.Name, StringComparer.Ordinal)
                .Select(Node).ToArray());

        var tree = units.OrderBy(unit => unit.DisplayOrder ?? int.MaxValue).ThenBy(unit => unit.Name, StringComparer.Ordinal)
            .Select(unit => new UnitNode(unit.Id, unit.Name, unit.DisplayOrder, unit.IsActive,
                topics.Where(topic => topic.UnitId == unit.Id && topic.ParentId is null)
                    .OrderBy(topic => topic.DisplayOrder ?? int.MaxValue).ThenBy(topic => topic.Name, StringComparer.Ordinal)
                    .Select(Node).ToArray()))
            .ToArray();
        return new LessonTreeResponse(lesson, tree);
    }

    public async Task<IReadOnlyList<OutcomeResponse>?> ListTopicOutcomesAsync(Guid topicId, CancellationToken cancellationToken)
    {
        if (!await db.Topics.AnyAsync(topic => topic.Id == topicId, cancellationToken)) return null;
        return await (from link in db.TopicOutcomes.AsNoTracking()
                      join outcome in db.Outcomes.AsNoTracking() on link.OutcomeId equals outcome.Id
                      where link.TopicId == topicId && link.IsApproved
                      orderby outcome.DisplayOrder, outcome.Code
                      select new OutcomeResponse(outcome.Id, outcome.Code, outcome.Name, outcome.ParentOutcomeId, outcome.SourceKind, outcome.IsArchived))
            .ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<ChangeSetResponse>> ListChangeSetsAsync(long afterSequence, int limit, CancellationToken cancellationToken) =>
        await db.ChangeSets.AsNoTracking().Where(set => set.Sequence > afterSequence).OrderBy(set => set.Sequence)
            .Take(Math.Clamp(limit, 1, MaxChangeSets))
            .Select(set => new ChangeSetResponse(set.Sequence, set.PublishedAt, set.Summary, set.Payload))
            .ToListAsync(cancellationToken);

    public async Task<string> GetSnapshotJsonAsync(CancellationToken cancellationToken)
    {
        // One consistent, read-only view: the lists and the sequence belong to the same moment.
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);
        await db.Database.ExecuteSqlRawAsync("SET TRANSACTION READ ONLY", cancellationToken);
        var snapshot = await db.Database.SqlQueryRaw<string>(CurriculumSnapshotSql.Query).SingleAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return snapshot;
    }

    public async Task<IReadOnlyList<ResolvedNode>> ResolveAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken)
    {
        var wanted = ids.Distinct().Take(ICurriculumReader.MaxResolve).ToArray();
        if (wanted.Length == 0) return [];
        var lessons = await db.Lessons.AsNoTracking().Where(item => wanted.Contains(item.Id)).ToListAsync(cancellationToken);
        var units = await db.Units.AsNoTracking().Where(item => wanted.Contains(item.Id)).ToListAsync(cancellationToken);
        var topics = await db.Topics.AsNoTracking().Where(item => wanted.Contains(item.Id)).ToListAsync(cancellationToken);
        var outcomes = await db.Outcomes.AsNoTracking().Where(item => wanted.Contains(item.Id)).ToListAsync(cancellationToken);

        // Names of the places above the units and topics, for their paths.
        var parentTopicIds = topics.Where(topic => topic.ParentId.HasValue).Select(topic => topic.ParentId!.Value).Except(topics.Select(t => t.Id)).ToArray();
        var parentTopics = (await db.Topics.AsNoTracking().Where(item => parentTopicIds.Contains(item.Id)).ToListAsync(cancellationToken))
            .Concat(topics).ToDictionary(topic => topic.Id);
        var unitIds = topics.Select(topic => topic.UnitId).Except(units.Select(unit => unit.Id)).ToArray();
        var allUnits = (await db.Units.AsNoTracking().Where(item => unitIds.Contains(item.Id)).ToListAsync(cancellationToken))
            .Concat(units).ToDictionary(unit => unit.Id);
        var lessonIds = units.Select(unit => unit.LessonId).Concat(topics.Select(topic => topic.LessonId)).Except(lessons.Select(l => l.Id)).ToArray();
        var allLessons = (await db.Lessons.AsNoTracking().Where(item => lessonIds.Contains(item.Id)).ToListAsync(cancellationToken))
            .Concat(lessons).ToDictionary(lesson => lesson.Id);

        string LessonName(Guid id) => allLessons.TryGetValue(id, out var lesson) ? lesson.Name : "?";
        string TopicPath(Domain.CurriculumTopic topic)
        {
            var names = new List<string> { topic.Name };
            var current = topic;
            while (current.ParentId is { } parentId && parentTopics.TryGetValue(parentId, out var parent))
            {
                names.Insert(0, parent.Name);
                current = parent;
            }
            names.Insert(0, allUnits.TryGetValue(topic.UnitId, out var unit) ? unit.Name : "?");
            names.Insert(0, LessonName(topic.LessonId));
            return string.Join(" › ", names);
        }

        var nodes = new List<ResolvedNode>();
        nodes.AddRange(lessons.Select(lesson => new ResolvedNode(lesson.Id, "lesson", null, lesson.Name, lesson.IsActive, lesson.Name,
            lesson.Id, lesson.GradeNumber, lesson.ExamCode, null)));
        nodes.AddRange(units.Select(unit => new ResolvedNode(unit.Id, "unit", null, unit.Name, unit.IsActive,
            $"{LessonName(unit.LessonId)} › {unit.Name}", unit.LessonId, allLessons.GetValueOrDefault(unit.LessonId)?.GradeNumber,
            allLessons.GetValueOrDefault(unit.LessonId)?.ExamCode, null)));
        nodes.AddRange(topics.Select(topic => new ResolvedNode(topic.Id, "topic", null, topic.Name, topic.IsActive, TopicPath(topic),
            topic.LessonId, allLessons.GetValueOrDefault(topic.LessonId)?.GradeNumber, allLessons.GetValueOrDefault(topic.LessonId)?.ExamCode, null)));
        nodes.AddRange(outcomes.Select(outcome => new ResolvedNode(outcome.Id, "outcome", outcome.Code, outcome.Name, !outcome.IsArchived,
            outcome.Code, null, null, null, outcome.ParentOutcomeId)));
        return nodes;
    }

    public async Task<PlacementResponse> CheckPlacementAsync(PlacementRequest request, CancellationToken cancellationToken)
    {
        var issues = new List<PlacementIssue>();
        void Wrong(string field, string code, string message) => issues.Add(new PlacementIssue(field, code, message, true));
        void Passive(string field, string code, string message) => issues.Add(new PlacementIssue(field, code, message, false));

        var outcomeIds = (request.OutcomeIds ?? []).Distinct().ToArray();
        if (outcomeIds.Length > 50) Wrong("outcomes", "Curriculum.TooManyOutcomes", "En çok 50 kazanım denetlenebilir.");
        var ids = new[] { request.LessonId, request.UnitId, request.TopicId }.OfType<Guid>().Concat(outcomeIds.Take(50)).ToArray();
        var nodes = await ResolveAsync(ids, cancellationToken);
        var byId = nodes.ToDictionary(node => node.Id);

        var lesson = request.LessonId is { } lessonId ? byId.GetValueOrDefault(lessonId) : null;
        if (request.LessonId is not null && lesson is not { Kind: "lesson" }) Wrong("lesson", "Curriculum.LessonNotFound", "Seçilen ders müfredatta yok.");
        else if (lesson is { IsActive: false }) Passive("lesson", "Curriculum.LessonInactive", $"\"{lesson.Name}\" dersi müfredatta pasif.");
        if (lesson is null && (request.UnitId is not null || request.TopicId is not null || outcomeIds.Length > 0))
            Wrong("lesson", "Curriculum.LessonRequired", "Ünite, konu ya da kazanım seçmeden önce ders seçilmelidir.");

        Domain.CurriculumUnit? unit = null;
        if (request.UnitId is { } unitId)
        {
            unit = await db.Units.AsNoTracking().FirstOrDefaultAsync(item => item.Id == unitId, cancellationToken);
            if (unit is null) Wrong("unit", "Curriculum.UnitNotFound", "Seçilen ünite müfredatta yok.");
            else if (lesson is not null && unit.LessonId != lesson.Id) Wrong("unit", "Curriculum.UnitNotInLesson", $"\"{unit.Name}\" ünitesi seçilen derste değil.");
            else if (!unit.IsActive) Passive("unit", "Curriculum.UnitInactive", $"\"{unit.Name}\" ünitesi müfredatta pasif.");
        }

        Domain.CurriculumTopic? topic = null;
        List<Domain.CurriculumTopic> lessonTopics = lesson is null
            ? []
            : await db.Topics.AsNoTracking().Where(item => item.LessonId == lesson.Id).ToListAsync(cancellationToken);
        if (request.TopicId is { } topicId)
        {
            topic = lessonTopics.FirstOrDefault(item => item.Id == topicId)
                ?? await db.Topics.AsNoTracking().FirstOrDefaultAsync(item => item.Id == topicId, cancellationToken);
            if (topic is null) Wrong("topic", "Curriculum.TopicNotFound", "Seçilen konu müfredatta yok.");
            else if (lesson is not null && topic.LessonId != lesson.Id) Wrong("topic", "Curriculum.TopicNotInLesson", $"\"{topic.Name}\" konusu seçilen derste değil.");
            else if (unit is not null && topic.UnitId != unit.Id) Wrong("topic", "Curriculum.TopicNotInUnit", $"\"{topic.Name}\" konusu seçilen ünitede değil.");
            else if (!topic.IsActive) Passive("topic", "Curriculum.TopicInactive", $"\"{topic.Name}\" konusu müfredatta pasif.");
        }

        if (outcomeIds.Length > 0 && lesson is not null)
        {
            // Topics an outcome may stand on: the chosen topic with the topics above and below it; with no topic, the whole lesson.
            HashSet<Guid> allowedTopics;
            if (topic is not null && topic.LessonId == lesson.Id)
            {
                allowedTopics = [topic.Id];
                var byParent = lessonTopics.Where(item => item.ParentId.HasValue).ToLookup(item => item.ParentId!.Value);
                var stack = new Stack<Guid>([topic.Id]);
                while (stack.Count > 0)
                    foreach (var child in byParent[stack.Pop()])
                        if (allowedTopics.Add(child.Id)) stack.Push(child.Id);
                var current = topic;
                while (current.ParentId is { } parentId && lessonTopics.FirstOrDefault(item => item.Id == parentId) is { } parent && allowedTopics.Add(parent.Id))
                    current = parent;
            }
            else allowedTopics = lessonTopics.Select(item => item.Id).ToHashSet();

            var parents = nodes.Where(node => node.Kind == "outcome" && node.ParentOutcomeId.HasValue).Select(node => node.ParentOutcomeId!.Value);
            var candidates = outcomeIds.Concat(parents).Distinct().ToArray();
            var topicList = allowedTopics.ToArray();
            var linked = (await db.TopicOutcomes.AsNoTracking()
                    .Where(link => link.IsApproved && candidates.Contains(link.OutcomeId) && topicList.Contains(link.TopicId))
                    .Select(link => link.OutcomeId).ToListAsync(cancellationToken))
                .ToHashSet();

            for (var i = 0; i < outcomeIds.Length && i < 50; i++)
            {
                var field = $"outcomes[{i}]";
                if (byId.GetValueOrDefault(outcomeIds[i]) is not { Kind: "outcome" } outcome) Wrong(field, "Curriculum.OutcomeNotFound", "Seçilen kazanım müfredatta yok.");
                else if (!linked.Contains(outcome.Id) && !(outcome.ParentOutcomeId is { } parent && linked.Contains(parent)))
                    Wrong(field, "Curriculum.OutcomeNotLinked", $"{outcome.Code} kazanımı seçilen konuya onaylı olarak bağlı değil.");
                else if (!outcome.IsActive) Passive(field, "Curriculum.OutcomeArchived", $"{outcome.Code} kazanımı arşivlenmiş.");
            }
        }

        return new PlacementResponse(issues.All(issue => !issue.Blocking), issues, nodes);
    }

    public async Task<IReadOnlyList<ExamSessionResponse>> ListExamSessionsAsync(CancellationToken cancellationToken) =>
        await (from session in db.ExamSessions.AsNoTracking()
               join exam in db.Exams.AsNoTracking() on session.ExamId equals exam.Id
               orderby exam.DisplayOrder, exam.Code, session.Date
               select new ExamSessionResponse(session.Id, exam.Id, exam.Code, session.Date, session.Label, session.ApplicationStart, session.ApplicationEnd))
            .ToListAsync(cancellationToken);

    public async Task<long> CurrentSequenceAsync(CancellationToken cancellationToken) =>
        await db.ChangeSets.AsNoTracking().MaxAsync(set => (long?)set.Sequence, cancellationToken) ?? 0;

    public async Task<LessonBundle?> GetLessonBundleAsync(Guid lessonId, CancellationToken cancellationToken)
    {
        // One consistent, read-only view: the tree, the links and the sequence belong to the same moment.
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);
        await db.Database.ExecuteSqlRawAsync("SET TRANSACTION READ ONLY", cancellationToken);
        var lesson = await db.Lessons.AsNoTracking().Where(item => item.Id == lessonId)
            .Select(item => new LessonResponse(item.Id, item.Name, item.GradeNumber, item.ExamCode, item.CurriculumVersionId, item.IsActive, item.SourceId))
            .FirstOrDefaultAsync(cancellationToken);
        if (lesson is null) return null;

        var units = await db.Units.AsNoTracking().Where(unit => unit.LessonId == lessonId)
            .OrderBy(unit => unit.DisplayOrder ?? int.MaxValue).ThenBy(unit => unit.Name)
            .Select(unit => new BundleUnit(unit.Id, unit.Name, unit.DisplayOrder, unit.IsActive)).ToListAsync(cancellationToken);
        var topics = await db.Topics.AsNoTracking().Where(topic => topic.LessonId == lessonId)
            .OrderBy(topic => topic.DisplayOrder ?? int.MaxValue).ThenBy(topic => topic.Name)
            .Select(topic => new BundleTopic(topic.Id, topic.UnitId, topic.ParentId, topic.Name, topic.DisplayOrder, topic.IsActive,
                topic.EstimatedMinutes, topic.YieldWeight))
            .ToListAsync(cancellationToken);
        var topicIds = topics.Select(topic => topic.Id).ToArray();
        var editionIds = await db.EditionLessonBindings.AsNoTracking().Where(binding => binding.LessonId == lessonId)
            .Select(binding => binding.EditionId).ToListAsync(cancellationToken);
        var links = await db.TopicOutcomes.AsNoTracking().Where(link => link.IsApproved && topicIds.Contains(link.TopicId))
            .OrderBy(link => link.TopicId).ThenBy(link => link.OutcomeId)
            .Select(link => new BundleLink(link.TopicId, link.OutcomeId)).ToListAsync(cancellationToken);
        var linkedOutcomes = links.Select(link => link.OutcomeId).Distinct().ToArray();
        var outcomes = await db.Outcomes.AsNoTracking()
            .Where(outcome => editionIds.Contains(outcome.EditionId) || linkedOutcomes.Contains(outcome.Id))
            .OrderBy(outcome => outcome.DisplayOrder).ThenBy(outcome => outcome.Code)
            .Select(outcome => new BundleOutcome(outcome.Id, outcome.EditionId, outcome.OfficialTopicId, outcome.ParentOutcomeId,
                outcome.Code, outcome.Name, outcome.DisplayOrder, outcome.IsArchived, outcome.SourceKind,
                db.OfficialTopics.Where(topic => topic.Id == outcome.OfficialTopicId).Select(topic => topic.LessonPeriods).FirstOrDefault()))
            .ToListAsync(cancellationToken);
        // The bound programmes and the programmes of linked outcomes (ADR-003 B3.4: Koçluk checks a linked outcome's programme).
        var allEditionIds = editionIds.Concat(outcomes.Select(outcome => outcome.EditionId)).Distinct().ToArray();
        var editions = (await db.OfficialEditions.AsNoTracking().Where(edition => allEditionIds.Contains(edition.Id))
            .OrderBy(edition => edition.Code).ToListAsync(cancellationToken))
            .Select(edition => new BundleEdition(edition.Id, edition.Code, edition.ExamCode, edition.GradeNumber, edition.SubjectName,
                edition.AcademicYearStart, edition.AcademicYearEnd, editionIds.Contains(edition.Id)))
            .ToList();
        var scopes = (await db.YksScopes.AsNoTracking().Where(scope => topicIds.Contains(scope.TopicId)).ToListAsync(cancellationToken))
            .OrderBy(scope => scope.TopicId).ThenBy(scope => scope.TestCode, StringComparer.Ordinal)
            .Select(scope => new BundleYksScope(scope.TopicId, scope.ExamCode, scope.ScoreType, scope.TestCode, scope.ForeignLanguage,
                scope.ExcludedOutcomeIds))
            .ToArray();
        var outcomeIds = outcomes.Select(outcome => outcome.Id).ToArray();
        var estimates = await db.DurationEstimates.AsNoTracking().Where(estimate => outcomeIds.Contains(estimate.OutcomeId))
            .OrderBy(estimate => estimate.OutcomeId).ThenBy(estimate => estimate.Number)
            .Select(estimate => new BundleEstimate(estimate.Id, estimate.OutcomeId, estimate.Number, estimate.LearningMinutes, estimate.PracticeMinutes,
                estimate.CheckMinutes, estimate.Method, estimate.Confidence, estimate.IsPublished))
            .ToListAsync(cancellationToken);
        var estimateIds = estimates.Select(estimate => estimate.Id).ToArray();
        var shares = await db.TopicOutcomeShares.AsNoTracking().Where(share => topicIds.Contains(share.TopicId) || estimateIds.Contains(share.EstimateId))
            .OrderBy(share => share.TopicId).ThenBy(share => share.OutcomeId).ThenBy(share => share.EstimateId)
            .Select(share => new BundleShare(share.TopicId, share.OutcomeId, share.EstimateId, share.LearningMinutes, share.PracticeMinutes,
                share.CheckMinutes, share.ScopeDescription))
            .ToListAsync(cancellationToken);
        var sequence = await db.ChangeSets.AsNoTracking().MaxAsync(set => (long?)set.Sequence, cancellationToken) ?? 0;
        await transaction.CommitAsync(cancellationToken);
        return new LessonBundle(lesson, units, topics, editions, outcomes, links, scopes, estimates, shares, sequence);
    }
}
