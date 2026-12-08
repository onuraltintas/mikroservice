using System.Data;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Curriculum.Application;
using Curriculum.Domain;
using EduPlatform.Shared.Kernel.Exceptions;
using Microsoft.EntityFrameworkCore;

namespace Curriculum.Infrastructure;

/// <summary>
/// "Müfredat Yönetimi" moved from Koçluk (ADR-003, step 4b; CoachingCurriculumManagementService). The rules are Koçluk's, for
/// the curriculum fields only, with the decisions of 07.12.2026: nodes are never deleted (deactivate or archive), topic–outcome
/// links are rejected instead of deleted, and a unit or topic move is in place or a copy as the admin chooses, because this service does not read Koçluk's
/// study records. Every edit is one transaction that records one change set (<see cref="CurriculumChangeRecorder"/>).
/// </summary>
public sealed class CurriculumManagementService(CurriculumDbContext db, CurriculumChangeRecorder recorder, TimeProvider clock) : ICurriculumManagement
{
    private const string Manual = "admin-manual";

    // ---------------------------------------------------------------- reads

    public async Task<CurriculumPage> ChildrenAsync(CurriculumChildrenQuery q, CancellationToken ct)
    {
        Kind(q.Kind);
        var size = q.PageSize ?? 25;
        if (q.Page is < 1 or > 10000 || q.Search?.Length > 200 || q.ParentId == Guid.Empty || q.Level is not (null or "root" or "sub" or "leaf")
            || size is < 1 or > 200 || q.LessonId == Guid.Empty || q.ExamCode?.Length > 20)
            throw Invalid("Arama ve sayfayı kontrol edin.");
        var exam = string.IsNullOrWhiteSpace(q.ExamCode) ? null : CurriculumExam.NormalizeCode(q.ExamCode);
        var links = db.TopicOutcomes.Where(m => !m.IsRejected);
        var all = q.All;
        var parent = q.ParentId;
        IQueryable<CurriculumNode> query;
        switch (q.Kind)
        {
            case CurriculumKinds.Exams:
                query = db.Exams.AsNoTracking().Select(x => new CurriculumNode
                    { Kind = CurriculumKinds.Exams, Id = x.Id, Name = x.Name, Code = x.Code, IsActive = x.IsActive, DisplayOrder = x.DisplayOrder });
                break;
            case CurriculumKinds.Programs:
                query = db.OfficialEditions.AsNoTracking().Select(x => new CurriculumNode
                {
                    Kind = CurriculumKinds.Programs, Id = x.Id, Name = x.SubjectName, Code = x.Code, ExamCode = x.ExamCode, GradeNumber = x.GradeNumber,
                    IsActive = true, AcademicYearStart = x.AcademicYearStart, AcademicYearEnd = x.AcademicYearEnd
                });
                break;
            case CurriculumKinds.ProgramTopics:
                query = db.OfficialTopics.AsNoTracking().Where(x => all || x.EditionId == parent).Select(x => new CurriculumNode
                {
                    Kind = CurriculumKinds.ProgramTopics, Id = x.Id, Name = x.Name, Code = x.Code, ParentId = x.EditionId, ParentKind = CurriculumKinds.Programs,
                    IsActive = true, OutcomeCount = x.OutcomeCount, LessonPeriods = x.LessonPeriods
                });
                break;
            case CurriculumKinds.Lessons:
                var owner = await db.Exams.AsNoTracking().SingleOrDefaultAsync(x => x.Id == parent, ct);
                var ownerCode = owner?.Code;
                var ownerId = owner?.Id;
                query = db.Lessons.AsNoTracking()
                    .Where(x => all || (ownerCode != null ? x.ExamCode == ownerCode : parent == null && x.ExamCode == null))
                    .Where(x => (exam == null || x.ExamCode == exam) && (q.LessonId == null || x.Id == q.LessonId) && (q.Active == null || x.IsActive == q.Active))
                    .Select(x => new CurriculumNode
                    {
                        Kind = CurriculumKinds.Lessons, Id = x.Id, Name = x.Name, ParentId = ownerId, ParentKind = CurriculumKinds.Exams, IsActive = x.IsActive,
                        GradeNumber = x.GradeNumber, ExamCode = x.ExamCode, CurriculumVersionId = x.CurriculumVersionId,
                        OutcomeCount = links.Count(m => db.Topics.Any(t => t.Id == m.TopicId && t.LessonId == x.Id)),
                        PendingLinkCount = links.Count(m => !m.IsApproved && db.Topics.Any(t => t.Id == m.TopicId && t.LessonId == x.Id))
                    });
                break;
            case CurriculumKinds.Units:
                query = from x in db.Units.AsNoTracking()
                        join l in db.Lessons on x.LessonId equals l.Id
                        where (all || x.LessonId == parent) && (exam == null || l.ExamCode == exam) && (q.LessonId == null || x.LessonId == q.LessonId)
                              && (q.Active == null || x.IsActive == q.Active)
                        select new CurriculumNode
                        {
                            Kind = CurriculumKinds.Units, Id = x.Id, Name = x.Name, ParentId = x.LessonId, ParentKind = CurriculumKinds.Lessons, IsActive = x.IsActive,
                            DisplayOrder = x.DisplayOrder, ExamCode = l.ExamCode,
                            OutcomeCount = links.Count(m => db.Topics.Any(t => t.Id == m.TopicId && t.UnitId == x.Id)),
                            PendingLinkCount = links.Count(m => !m.IsApproved && db.Topics.Any(t => t.Id == m.TopicId && t.UnitId == x.Id))
                        };
                break;
            case CurriculumKinds.Topics:
                var underUnit = await db.Units.AnyAsync(x => x.Id == parent, ct);
                var level = q.Level;
                query = from x in db.Topics.AsNoTracking()
                        join l in db.Lessons on x.LessonId equals l.Id
                        where (all || (underUnit ? x.UnitId == parent && x.ParentId == null : x.ParentId == parent))
                              && (level != "root" || x.ParentId == null) && (level != "sub" || x.ParentId != null)
                              && (level != "leaf" || !db.Topics.Any(child => child.ParentId == x.Id))
                              && (exam == null || l.ExamCode == exam) && (q.LessonId == null || x.LessonId == q.LessonId) && (q.Active == null || x.IsActive == q.Active)
                        select new CurriculumNode
                        {
                            Kind = CurriculumKinds.Topics, Id = x.Id, Name = x.Name, ParentId = x.ParentId ?? x.UnitId,
                            ParentKind = x.ParentId == null ? CurriculumKinds.Units : CurriculumKinds.Topics, IsActive = x.IsActive, DisplayOrder = x.DisplayOrder,
                            ExamCode = l.ExamCode, OutcomeCount = links.Count(m => m.TopicId == x.Id), PendingLinkCount = links.Count(m => m.TopicId == x.Id && !m.IsApproved),
                            EstimatedMinutes = x.EstimatedMinutes, YieldWeight = x.YieldWeight
                        };
                break;
            default:
                query = db.Outcomes.AsNoTracking()
                    .Where(x => all || (parent == null ? !links.Any(m => m.OutcomeId == x.Id) : db.TopicOutcomes.Any(m => m.OutcomeId == x.Id && m.TopicId == parent)))
                    .Where(x => (exam == null || db.OfficialEditions.Any(e => e.Id == x.EditionId && e.ExamCode == exam))
                        && (q.LessonId == null || links.Any(m => m.OutcomeId == x.Id && db.Topics.Any(t => t.Id == m.TopicId && t.LessonId == q.LessonId)))
                        && (q.Active == null || x.IsArchived != q.Active))
                    .Select(x => new CurriculumNode
                    {
                        Kind = CurriculumKinds.Outcomes, Id = x.Id, Name = x.Name, ParentId = parent, ParentKind = CurriculumKinds.Topics, IsActive = !x.IsArchived,
                        DisplayOrder = x.DisplayOrder, Code = x.Code, OfficialTopicId = x.OfficialTopicId, ParentOutcomeId = x.ParentOutcomeId, SourcePage = x.SourcePage,
                        Notes = x.Notes, SourceKind = x.SourceKind, SourceUrl = x.SourceUrl, PendingLinkCount = links.Count(m => m.OutcomeId == x.Id && !m.IsApproved)
                    });
                break;
        }

        // The term is a parameter, never interpolated SQL.
        query = q.Kind == CurriculumKinds.Outcomes ? query.WhereContains(q.Search, x => x.Name, x => x.Code) : query.WhereContains(q.Search, x => x.Name);
        var total = await query.CountAsync(ct);
        var items = await query.OrderBy(x => x.DisplayOrder ?? 0).ThenBy(x => x.Name).ThenBy(x => x.Id).Skip((q.Page - 1) * size).Take(size).ToArrayAsync(ct);
        if (all) for (var i = 0; i < items.Length; i++) items[i] = items[i] with { Path = await PathAsync(items[i].Kind, items[i].Id, ct) };
        return new(items, total, q.Page, size);
    }

    public async Task<CurriculumNode> GetAsync(string kind, Guid id, CancellationToken ct) => await DescribeAsync(await LoadAsync(kind, id, ct), ct);

    // ---------------------------------------------------------------- writes

    public Task<CurriculumNode> SaveAsync(string kind, Guid? id, CurriculumSaveRequest r, Guid user, CancellationToken ct) =>
        WriteAsync(kind, id, r.Fingerprint, r.Reason, user, id.HasValue ? "Düzenleme" : "Ekleme", async changes =>
        {
            if (id.HasValue)
            {
                var entity = await LoadAsync(kind, id.Value, ct);
                switch (entity)
                {
                    case CurriculumExam exam:
                        if (CurriculumExam.NormalizeCode(r.Code) != exam.Code)
                            throw Invalid("Sınav kodu tarihsel bağlantıları korumak için değiştirilemez. Yeni sınav türü ekleyin.");
                        exam.Edit(r.Name, r.DisplayOrder ?? 0);
                        break;
                    case OfficialEdition edition:
                        await EditProgramAsync(edition, r, ct);
                        break;
                    case OfficialTopic topic:
                        if (await db.OfficialTopics.AnyAsync(x => x.EditionId == topic.EditionId && x.Code == r.Code && x.Id != topic.Id, ct))
                            throw Invalid("Program konu kodu zaten var.");
                        topic.Edit(r.Code ?? "", r.Name, r.OutcomeCount ?? topic.OutcomeCount, r.LessonPeriods ?? topic.LessonPeriods);
                        break;
                    case CurriculumLesson lesson:
                        await ValidateExamAsync(r.ExamCode, ct);
                        await ValidateLessonScopeAsync(lesson.Id, r.Name, r.GradeNumber, r.ExamCode, ct);
                        lesson.Edit(r.Name, r.GradeNumber, r.ExamCode);
                        await AssignVersionAsync(lesson, r.CurriculumVersionId, ct);
                        break;
                    case CurriculumUnit unit: unit.Edit(r.Name, r.DisplayOrder); break;
                    case CurriculumTopic topic:
                        topic.Edit(r.Name, r.DisplayOrder);
                        if (r.YieldWeight is { } yieldWeight) topic.SetStudy(r.EstimatedMinutes, yieldWeight);
                        break;
                    case CurriculumOutcome outcome:
                        if (r.OfficialTopicId.HasValue && r.OfficialTopicId != outcome.OfficialTopicId)
                            throw Invalid("Resmî program bağlantısını değiştirmek için yeni kazanım oluşturun.");
                        await UniqueOutcomeAsync(outcome.EditionId, r.Code, outcome.Id, ct);
                        outcome.Edit(r.Code ?? "", r.Name, r.Notes ?? "", r.SourcePage ?? outcome.SourcePage, r.DisplayOrder ?? outcome.DisplayOrder);
                        break;
                }
                Track(changes, entity);
                return entity;
            }

            switch (kind)
            {
                case CurriculumKinds.Exams:
                    var code = CurriculumExam.NormalizeCode(r.Code);
                    if (await db.Exams.AnyAsync(x => x.Code == code, ct)) throw Invalid("Bu sınav kodu zaten var.");
                    return Add(changes, CurriculumExam.Create(Guid.NewGuid(), code, r.Name, r.DisplayOrder ?? 0));
                case CurriculumKinds.Programs:
                    await ValidateExamAsync(r.ExamCode, ct);
                    if (await db.OfficialEditions.AnyAsync(x => x.Code == r.Code, ct)) throw Invalid("Program kodu zaten var.");
                    return Add(changes, OfficialEdition.Create(Guid.NewGuid(), r.Code ?? "", r.ExamCode ?? "", r.GradeNumber, r.Name, r.AcademicYearStart ?? 0,
                        r.AcademicYearEnd ?? 0, r.SourceUrl ?? "", r.DocumentSha256 ?? "", r.ScopeEvidenceUrl ?? "", null));
                case CurriculumKinds.ProgramTopics:
                    var editionId = Required(r.ParentId);
                    await LoadAsync(CurriculumKinds.Programs, editionId, ct);
                    if (await db.OfficialTopics.AnyAsync(x => x.EditionId == editionId && x.Code == r.Code, ct)) throw Invalid("Program konu kodu zaten var.");
                    return Add(changes, OfficialTopic.Create(Guid.NewGuid(), editionId, r.Code ?? "", r.Name, r.OutcomeCount ?? 0, r.LessonPeriods));
                case CurriculumKinds.Lessons:
                    var parentExam = r.ParentId.HasValue ? await db.Exams.SingleOrDefaultAsync(x => x.Id == r.ParentId, ct) : null;
                    if (r.ParentId.HasValue && parentExam is null) throw Invalid("Geçerli sınav türü seçin.");
                    if (parentExam is not null && parentExam.Code != r.ExamCode?.Trim().ToUpperInvariant())
                        throw Invalid("Dersin sınavı seçilen üst kayıtla aynı olmalıdır.");
                    await ValidateExamAsync(r.ExamCode, ct);
                    var lesson = Add(changes, CurriculumLesson.Create(Guid.NewGuid(), Manual, Guid.NewGuid().ToString("N"), r.Name, r.GradeNumber, r.ExamCode, null, false));
                    await AssignVersionAsync(lesson, r.CurriculumVersionId, ct);
                    return lesson;
                case CurriculumKinds.Units:
                    var unitLesson = (CurriculumLesson)await LoadAsync(CurriculumKinds.Lessons, Required(r.ParentId), ct);
                    return Add(changes, CurriculumUnit.Create(Guid.NewGuid(), Manual, Guid.NewGuid().ToString("N"), unitLesson.Id, r.Name, r.DisplayOrder, false));
                case CurriculumKinds.Topics:
                    var place = await TopicParentAsync(Required(r.ParentId), r.MoveParentOutcomes, ct);
                    var created = CurriculumTopic.Create(Guid.NewGuid(), Manual, Guid.NewGuid().ToString("N"), place.LessonId, place.UnitId, place.ParentId,
                        r.Name, r.DisplayOrder, false);
                    created.SetStudy(r.EstimatedMinutes, r.YieldWeight ?? CurriculumTopic.DefaultYieldWeight);
                    var added = Add(changes, created);
                    if (place.ParentId is { } upper && r.MoveParentOutcomes)
                        foreach (var link in await db.TopicOutcomes.Where(x => x.TopicId == upper && !x.IsRejected).ToArrayAsync(ct))
                        {
                            await LinkAsync(changes, added.Id, link.OutcomeId, Evidence("Üst konudan alt konuya aktarıldı; kapsamı yeniden inceleyin. ", r.Reason), ct);
                            Reject(changes, link, user);
                        }
                    return added;
                default:
                    var target = (CurriculumTopic)await LoadAsync(CurriculumKinds.Topics, Required(r.ParentId), ct);
                    await LeafAsync(target, ct);
                    var official = await db.OfficialTopics.SingleOrDefaultAsync(x => x.Id == r.OfficialTopicId, ct)
                        ?? throw Invalid("Kazanımın program konu grubunu seçin.");
                    await OutcomeScopeAsync(target, official.EditionId, ct);
                    await UniqueOutcomeAsync(official.EditionId, r.Code, null, ct);
                    if (r.ParentOutcomeId is { } upperOutcome
                        && !await db.Outcomes.AnyAsync(x => x.Id == upperOutcome && x.EditionId == official.EditionId && x.ParentOutcomeId == null, ct))
                        throw Invalid("Alt kazanımın üst kazanımı aynı programda ve kendisi üst kazanım olmalıdır.");
                    var kindOfSource = r.SourceKind ?? OutcomeSourceKinds.Official;
                    var outcome = Add(changes, CurriculumOutcome.Create(Guid.NewGuid(), official.EditionId, official.Id, r.ParentOutcomeId, r.Code ?? "", r.Name, r.Notes,
                        kindOfSource == OutcomeSourceKinds.Official ? r.SourcePage ?? 1 : r.SourcePage, kindOfSource, r.SourceUrl, r.DisplayOrder ?? 1, false));
                    await LinkAsync(changes, target.Id, outcome.Id, Evidence("", r.Reason), ct);
                    return outcome;
            }
        }, ct);

    public Task<CurriculumNode> MoveAsync(string kind, Guid id, CurriculumMoveRequest r, Guid user, CancellationToken ct) =>
        WriteAsync(kind, id, r.Fingerprint, r.Reason, user, r.Copy ? "Kopyalayarak taşıma" : "Taşıma", async changes =>
        {
            var entity = await LoadAsync(kind, id, ct);
            switch (entity)
            {
                case CurriculumLesson lesson:
                    var exam = await db.Exams.SingleOrDefaultAsync(x => x.Id == r.DestinationId, ct) ?? throw Invalid("Geçerli hedef sınav türü seçin.");
                    if (lesson.IsActive && !exam.IsActive) throw Invalid("Aktif dersi pasif sınav türüne taşıyamazsınız.");
                    await ValidateLessonScopeAsync(lesson.Id, lesson.Name, lesson.GradeNumber, exam.Code, ct);
                    lesson.Edit(lesson.Name, lesson.GradeNumber, exam.Code);
                    Track(changes, lesson);
                    return lesson;

                case CurriculumOutcome outcome:
                    var target = (CurriculumTopic)await LoadAsync(CurriculumKinds.Topics, Required(r.DestinationId), ct);
                    await LeafAsync(target, ct);
                    await OutcomeScopeAsync(target, outcome.EditionId, ct);
                    if (!r.SourceTopicId.HasValue || r.SourceTopicId == target.Id) throw Invalid("Kaynak ve farklı hedef konu seçin.");
                    var old = await db.TopicOutcomes.SingleOrDefaultAsync(x => x.TopicId == r.SourceTopicId && x.OutcomeId == id && !x.IsRejected, ct)
                        ?? throw Conflict("Kaynak konu bağlantısı değişmiş.");
                    await LinkAsync(changes, target.Id, id, Evidence("Taşıma sonrası kapsamı yeniden onaylayın. ", r.Reason), ct);
                    Reject(changes, old, user);
                    return outcome;

                case CurriculumUnit unit:
                    var lessonTarget = (CurriculumLesson)await LoadAsync(CurriculumKinds.Lessons, Required(r.DestinationId), ct);
                    if (unit.IsActive && !lessonTarget.IsActive) throw Invalid("Aktif üniteyi pasif derse taşıyamazsınız.");
                    if (lessonTarget.Id == unit.LessonId) throw Invalid("Farklı hedef ders seçin.");
                    await CompatibleAsync(unit.LessonId, lessonTarget.Id, ct);
                    var branch = await db.Topics.Where(x => x.UnitId == unit.Id).ToArrayAsync(ct);
                    if (!r.Copy)
                    {
                        unit.MoveTo(lessonTarget.Id);
                        Track(changes, unit);
                        foreach (var topic in branch) { topic.MoveTo(lessonTarget.Id, unit.Id, topic.ParentId); Track(changes, topic); }
                        return unit;
                    }
                    var copy = Add(changes, CurriculumUnit.Create(Guid.NewGuid(), Manual, Guid.NewGuid().ToString("N"), lessonTarget.Id, unit.Name, unit.DisplayOrder,
                        unit.IsActive && lessonTarget.IsActive));
                    foreach (var root in branch.Where(x => x.ParentId == null)) await CopyTopicAsync(changes, root, lessonTarget.Id, copy.Id, null, branch, user, ct);
                    unit.SetActive(false);
                    Track(changes, unit);
                    return copy;

                case CurriculumTopic source:
                    var place = await TopicParentAsync(Required(r.DestinationId), false, ct);
                    var destinationUnit = (CurriculumUnit)await LoadAsync(CurriculumKinds.Units, place.UnitId, ct);
                    var destinationTopic = place.ParentId is { } p ? (CurriculumTopic)await LoadAsync(CurriculumKinds.Topics, p, ct) : null;
                    if (source.IsActive && (!destinationUnit.IsActive || destinationTopic is { IsActive: false }))
                        throw Invalid("Aktif konuyu pasif üst kayda taşıyamazsınız.");
                    if (r.DestinationId == source.Id || await db.Topics.AnyAsync(x => x.Id == r.DestinationId && x.ParentId == source.Id, ct))
                        throw Invalid("Konu kendisine veya alt konusuna taşınamaz.");
                    if (place.UnitId == source.UnitId && place.ParentId == source.ParentId) throw Invalid("Farklı hedef konum seçin.");
                    var descendants = await db.Topics.Where(x => x.ParentId == source.Id).ToArrayAsync(ct);
                    if (place.ParentId.HasValue && descendants.Length > 0) throw Invalid("Alt konuları olan konu yalnız üniteye taşınabilir.");
                    await CompatibleAsync(source.LessonId, place.LessonId, ct);
                    if (!r.Copy)
                    {
                        source.MoveTo(place.LessonId, place.UnitId, place.ParentId);
                        Track(changes, source);
                        foreach (var child in descendants) { child.MoveTo(place.LessonId, place.UnitId, source.Id); Track(changes, child); }
                        return source;
                    }
                    return await CopyTopicAsync(changes, source, place.LessonId, place.UnitId, place.ParentId, descendants, user, ct);
            }
            throw Invalid("Ders grubu kök kayıttır; taşınmaz.");
        }, ct);

    public Task<CurriculumNode> SetActiveAsync(string kind, Guid id, CurriculumStatusRequest r, Guid user, CancellationToken ct) =>
        WriteAsync(kind, id, r.Fingerprint, r.Reason, user, r.IsActive ? "Etkinleştirme" : "Pasife alma", async changes =>
        {
            var entity = await LoadAsync(kind, id, ct);
            if (r.IsActive) await ActiveParentAsync(entity, ct);
            else if (await ActiveChildrenAsync(entity, ct)) throw Invalid("Önce aktif alt kayıtları pasife alın.");
            switch (entity)
            {
                case CurriculumExam exam: exam.SetActive(r.IsActive); break;
                case OfficialEdition or OfficialTopic: throw Invalid("Kaynak program kayıtları için durum değişikliği yerine yeni program kaydı kullanın.");
                case CurriculumLesson lesson: lesson.SetActive(r.IsActive); break;
                case CurriculumUnit unit: unit.SetActive(r.IsActive); break;
                case CurriculumTopic topic: topic.SetActive(r.IsActive); break;
                case CurriculumOutcome outcome: outcome.SetArchived(!r.IsActive); break;
            }
            Track(changes, entity);
            return entity;
        }, ct);

    /// <summary>
    /// One edit: under one lock, the node must still show the fingerprint the admin saw; the edit and its change set are
    /// saved together. The change set's summary is the action and the admin's reason (the audit trail of the tree).
    /// </summary>
    private async Task<CurriculumNode> WriteAsync(string kind, Guid? id, string? fingerprint, string reason, Guid user, string action,
        Func<CurriculumChanges, Task<object>> operation, CancellationToken ct)
    {
        Kind(kind);
        var why = (reason ?? "").Trim();
        if (why.Length is < 5 or > 500) throw Invalid("5–500 karakterlik işlem gerekçesi girin.");
        if (user == Guid.Empty) throw new BusinessRuleException("Authorization.Forbidden", "Müfredat yönetimi yalnız sistem yöneticisine açıktır.");
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);
        try
        {
            await db.Database.ExecuteSqlRawAsync("SET LOCAL lock_timeout = '3s'", ct);
            await db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(4188, 200)", ct);
            if (id.HasValue)
            {
                var current = await LoadAsync(kind, id.Value, ct);
                await db.Entry(current).ReloadAsync(ct);
                if (string.IsNullOrEmpty(fingerprint) || (await DescribeAsync(current, ct)).Fingerprint != fingerprint)
                    throw Conflict("Kayıt veya bağlantıları değişmiş. Güncel kaydı yeniden açın.");
            }

            var changes = new CurriculumChanges();
            var entity = await operation(changes);
            await db.SaveChangesAsync(ct);
            var label = $"{KindLabel(kind)} {action.ToLowerInvariant()}: {why}";
            var sequence = await recorder.RecordAsync(label.Length <= 500 ? label : label[..500], user, clock.GetUtcNow().UtcDateTime, changes, ct);
            var node = await DescribeAsync(entity, ct) with { ChangeSet = sequence };
            await transaction.CommitAsync(ct);
            return node;
        }
        catch
        {
            db.ChangeTracker.Clear();
            throw;
        }
    }

    // ---------------------------------------------------------------- the node as the screen shows it

    private async Task<CurriculumNode> DescribeAsync(object entity, CancellationToken ct)
    {
        var node = entity switch
        {
            CurriculumExam e => new CurriculumNode { Kind = CurriculumKinds.Exams, Id = e.Id, Name = e.Name, IsActive = e.IsActive, DisplayOrder = e.DisplayOrder, Code = e.Code },
            OfficialEdition p => new CurriculumNode
            {
                Kind = CurriculumKinds.Programs, Id = p.Id, Name = p.SubjectName, IsActive = true, GradeNumber = p.GradeNumber, ExamCode = p.ExamCode, Code = p.Code,
                AcademicYearStart = p.AcademicYearStart, AcademicYearEnd = p.AcademicYearEnd, SourceUrl = p.SourceUrl, DocumentSha256 = p.DocumentSha256,
                ScopeEvidenceUrl = p.ScopeEvidenceUrl
            },
            OfficialTopic t => new CurriculumNode
            {
                Kind = CurriculumKinds.ProgramTopics, Id = t.Id, Name = t.Name, ParentId = t.EditionId, ParentKind = CurriculumKinds.Programs, IsActive = true, Code = t.Code,
                OutcomeCount = t.OutcomeCount, LessonPeriods = t.LessonPeriods
            },
            CurriculumLesson l => new CurriculumNode
            {
                Kind = CurriculumKinds.Lessons, Id = l.Id, Name = l.Name, ParentId = await db.Exams.Where(x => x.Code == l.ExamCode).Select(x => (Guid?)x.Id).SingleOrDefaultAsync(ct),
                ParentKind = CurriculumKinds.Exams, IsActive = l.IsActive, GradeNumber = l.GradeNumber, ExamCode = l.ExamCode, CurriculumVersionId = l.CurriculumVersionId
            },
            CurriculumUnit u => new CurriculumNode
                { Kind = CurriculumKinds.Units, Id = u.Id, Name = u.Name, ParentId = u.LessonId, ParentKind = CurriculumKinds.Lessons, IsActive = u.IsActive, DisplayOrder = u.DisplayOrder },
            CurriculumTopic t => new CurriculumNode
            {
                Kind = CurriculumKinds.Topics, Id = t.Id, Name = t.Name, ParentId = t.ParentId ?? t.UnitId, ParentKind = t.ParentId.HasValue ? CurriculumKinds.Topics : CurriculumKinds.Units,
                IsActive = t.IsActive, DisplayOrder = t.DisplayOrder, EstimatedMinutes = t.EstimatedMinutes, YieldWeight = t.YieldWeight,
                OutcomeCount = await db.TopicOutcomes.CountAsync(x => x.TopicId == t.Id && !x.IsRejected, ct),
                PendingLinkCount = await db.TopicOutcomes.CountAsync(x => x.TopicId == t.Id && !x.IsRejected && !x.IsApproved, ct)
            },
            CurriculumOutcome o => new CurriculumNode
            {
                Kind = CurriculumKinds.Outcomes, Id = o.Id, Name = o.Name, ParentKind = CurriculumKinds.Topics, IsActive = !o.IsArchived, DisplayOrder = o.DisplayOrder, Code = o.Code,
                OfficialTopicId = o.OfficialTopicId, ParentOutcomeId = o.ParentOutcomeId, SourcePage = o.SourcePage, Notes = o.Notes, SourceKind = o.SourceKind, SourceUrl = o.SourceUrl,
                PendingLinkCount = await db.TopicOutcomes.CountAsync(x => x.OutcomeId == o.Id && !x.IsRejected && !x.IsApproved, ct)
            },
            _ => throw Invalid("Geçersiz müfredat kaydı.")
        };

        if (entity is CurriculumOutcome outcome)
        {
            var mappings = new List<CurriculumMapping>();
            foreach (var link in await db.TopicOutcomes.AsNoTracking().Where(x => x.OutcomeId == outcome.Id).OrderBy(x => x.TopicId).ToArrayAsync(ct))
                mappings.Add(new(link.TopicId, await PathAsync(CurriculumKinds.Topics, link.TopicId, ct),
                    link.IsRejected ? "rejected" : link.IsApproved ? "approved" : "pending", link.Evidence));
            node = node with
            {
                Mappings = mappings,
                SourceIds = await db.OutcomeSources.AsNoTracking().Where(x => x.OutcomeId == outcome.Id).OrderBy(x => x.Source).ThenBy(x => x.SourceId)
                    .Select(x => new CurriculumSourceId(x.Source, x.SourceId)).ToArrayAsync(ct)
            };
        }

        var label = entity is CurriculumLesson lesson ? LessonLabel(lesson) : node.Name;
        var path = node.ParentId.HasValue ? await PathAsync(node.ParentKind!, node.ParentId.Value, ct) + " / " + label : label;
        var fingerprint = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new { entity, node.Mappings, node.SourceIds }))));
        return node with { Path = path, Fingerprint = fingerprint };
    }

    private async Task<string> PathAsync(string kind, Guid id, CancellationToken ct) => await LoadAsync(kind, id, ct) switch
    {
        // Same as Koçluk: no "YDS, YDS" when the exam's name is its code.
        CurriculumExam e => string.Equals(e.Name.Trim(), e.Code, StringComparison.OrdinalIgnoreCase) ? e.Name : e.Name + ", " + e.Code,
        OfficialEdition p => p.SubjectName + ", " + p.Code,
        OfficialTopic t => await PathAsync(CurriculumKinds.Programs, t.EditionId, ct) + " / " + t.Name,
        CurriculumLesson l => LessonLabel(l),
        CurriculumUnit u => await PathAsync(CurriculumKinds.Lessons, u.LessonId, ct) + " / " + u.Name,
        CurriculumTopic t => await PathAsync(t.ParentId.HasValue ? CurriculumKinds.Topics : CurriculumKinds.Units, t.ParentId ?? t.UnitId, ct) + " / " + t.Name,
        _ => ""
    };

    private static string LessonLabel(CurriculumLesson l) =>
        l.Name + (l.GradeNumber.HasValue ? $", {l.GradeNumber}. sınıf" : "") + (l.ExamCode is null ? "" : ", " + l.ExamCode);

    private static string KindLabel(string kind) => kind switch
    {
        CurriculumKinds.Exams => "Sınav", CurriculumKinds.Programs => "Program", CurriculumKinds.ProgramTopics => "Program konusu",
        CurriculumKinds.Lessons => "Ders", CurriculumKinds.Units => "Ünite", CurriculumKinds.Topics => "Konu", _ => "Kazanım"
    };

    // ---------------------------------------------------------------- rules (Koçluk's, curriculum fields only)

    private async Task<object> LoadAsync(string kind, Guid id, CancellationToken ct)
    {
        Kind(kind);
        object? entity = kind switch
        {
            CurriculumKinds.Exams => await db.Exams.FindAsync([id], ct),
            CurriculumKinds.Programs => await db.OfficialEditions.FindAsync([id], ct),
            CurriculumKinds.ProgramTopics => await db.OfficialTopics.FindAsync([id], ct),
            CurriculumKinds.Lessons => await db.Lessons.FindAsync([id], ct),
            CurriculumKinds.Units => await db.Units.FindAsync([id], ct),
            CurriculumKinds.Topics => await db.Topics.FindAsync([id], ct),
            _ => await db.Outcomes.FindAsync([id], ct)
        };
        return entity ?? throw new KeyNotFoundException("Müfredat kaydı bulunamadı.");
    }

    private async Task<(Guid LessonId, Guid UnitId, Guid? ParentId)> TopicParentAsync(Guid id, bool allowOutcomes, CancellationToken ct)
    {
        if (await db.Units.FindAsync([id], ct) is { } unit) return (unit.LessonId, unit.Id, null);
        var parent = (CurriculumTopic)await LoadAsync(CurriculumKinds.Topics, id, ct);
        if (parent.ParentId.HasValue) throw Invalid("Hiyerarşi konu ve alt konu olmak üzere iki düzeylidir.");
        if (!allowOutcomes && await db.TopicOutcomes.AnyAsync(x => x.TopicId == id && !x.IsRejected, ct))
            throw Invalid("Üst konudaki kazanımları yeni alt konuya aktarmayı açıkça onaylayın.");
        return (parent.LessonId, parent.UnitId, parent.Id);
    }

    private async Task LeafAsync(CurriculumTopic topic, CancellationToken ct)
    {
        if (await db.Topics.AnyAsync(x => x.ParentId == topic.Id, ct)) throw Invalid("Kazanımı en alt düzeydeki konuya bağlayın.");
    }

    private async Task CompatibleAsync(Guid from, Guid to, CancellationToken ct)
    {
        var a = (CurriculumLesson)await LoadAsync(CurriculumKinds.Lessons, from, ct);
        var b = (CurriculumLesson)await LoadAsync(CurriculumKinds.Lessons, to, ct);
        if (a.CurriculumVersionId != b.CurriculumVersionId || a.ExamCode != b.ExamCode || a.GradeNumber != b.GradeNumber || a.Name != b.Name)
            throw Invalid("Taşıma aynı ders, sınıf, sınav ve program sürümü kapsamındaki kayıtlar arasında yapılabilir.");
    }

    private async Task OutcomeScopeAsync(CurriculumTopic topic, Guid editionId, CancellationToken ct)
    {
        var lesson = (CurriculumLesson)await LoadAsync(CurriculumKinds.Lessons, topic.LessonId, ct);
        var edition = await db.OfficialEditions.SingleAsync(x => x.Id == editionId, ct);
        if (lesson.Name != edition.SubjectName || lesson.ExamCode != edition.ExamCode
            || (lesson.GradeNumber.HasValue && edition.GradeNumber.HasValue && lesson.GradeNumber != edition.GradeNumber))
            throw Invalid("Kazanım programı hedef ders, sınav ve sınıf kapsamıyla uyuşmuyor.");
    }

    private async Task UniqueOutcomeAsync(Guid edition, string? code, Guid? id, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(code) || await db.Outcomes.AnyAsync(x => x.EditionId == edition && x.Code == code.Trim() && x.Id != id, ct))
            throw Invalid("Program içinde benzersiz kazanım kodu girin.");
    }

    private async Task ValidateExamAsync(string? code, CancellationToken ct)
    {
        if (code is null) return; // school lessons keep their unclassified scope
        var normalized = CurriculumExam.NormalizeCode(code);
        if (!await db.Exams.AnyAsync(x => x.Code == normalized, ct)) throw Invalid("Kayıtlı bir sınav türü seçin.");
    }

    /// <summary>Koçluk's rule: a lesson bound to a shared YKS edition, or with linked outcomes, keeps the scope of its programme.</summary>
    private async Task ValidateLessonScopeAsync(Guid lessonId, string name, int? grade, string? exam, CancellationToken ct)
    {
        var examCode = exam?.Trim().ToUpperInvariant();
        var bindings = db.EditionLessonBindings.Where(x => x.LessonId == lessonId);
        if (await bindings.AnyAsync(ct))
        {
            var current = await db.Lessons.AsNoTracking().SingleAsync(x => x.Id == lessonId, ct);
            if (current.Name != name.Trim() || current.GradeNumber != grade || current.ExamCode != examCode)
                throw Invalid("Ortak YKS programına bağlı dersin adı veya sınav kapsamı bu ekrandan değiştirilemez; kapsam bağlantıları birlikte incelenmelidir.");
        }
        var editions = await (from topic in db.Topics
                              join link in db.TopicOutcomes on topic.Id equals link.TopicId
                              join outcome in db.Outcomes on link.OutcomeId equals outcome.Id
                              join edition in db.OfficialEditions on outcome.EditionId equals edition.Id
                              where topic.LessonId == lessonId && !bindings.Any(b => b.EditionId == edition.Id)
                              select new { edition.SubjectName, edition.GradeNumber, edition.ExamCode }).Distinct().ToArrayAsync(ct);
        if (editions.Any(x => x.SubjectName != name.Trim() || x.ExamCode != examCode || (grade.HasValue && x.GradeNumber.HasValue && grade != x.GradeNumber)))
            throw Invalid("Ders adı, sınıfı veya sınavı bağlı kazanımların program kapsamıyla uyuşmuyor. Farklı kapsam için yeni ders ve program kaydı oluşturun.");
    }

    private async Task AssignVersionAsync(CurriculumLesson lesson, Guid? versionId, CancellationToken ct)
    {
        if (!versionId.HasValue) return;
        if (!await db.Versions.AnyAsync(x => x.Id == versionId, ct)) throw Invalid("Geçerli ders programını seçin.");
        lesson.AssignVersion(versionId.Value);
    }

    private async Task EditProgramAsync(OfficialEdition edition, CurriculumSaveRequest r, CancellationToken ct)
    {
        await ValidateExamAsync(r.ExamCode, ct);
        if (await db.OfficialEditions.AnyAsync(x => x.Code == r.Code && x.Id != edition.Id, ct)) throw Invalid("Program kodu zaten var.");
        var scopeChanged = r.Code != edition.Code || r.Name != edition.SubjectName || r.ExamCode != edition.ExamCode || r.GradeNumber != edition.GradeNumber
            || r.AcademicYearStart != edition.AcademicYearStart || r.AcademicYearEnd != edition.AcademicYearEnd || r.SourceUrl != edition.SourceUrl
            || r.DocumentSha256 != edition.DocumentSha256 || r.ScopeEvidenceUrl != edition.ScopeEvidenceUrl;
        if (scopeChanged && await db.Outcomes.AnyAsync(x => x.EditionId == edition.Id, ct))
            throw Conflict("Kazanımı olan programın kaynak ve kapsamı değiştirilemez. Yeni program ekleyin; mevcut planlar korunur.");
        edition.Edit(r.Code ?? "", r.ExamCode ?? "", r.GradeNumber, r.Name, r.AcademicYearStart ?? 0, r.AcademicYearEnd ?? 0, r.SourceUrl ?? "",
            r.DocumentSha256 ?? "", r.ScopeEvidenceUrl ?? "");
    }

    private async Task<bool> ActiveChildrenAsync(object entity, CancellationToken ct) => entity switch
    {
        CurriculumExam exam => await db.Lessons.AnyAsync(x => x.ExamCode == exam.Code && x.IsActive, ct),
        CurriculumLesson lesson => await db.Units.AnyAsync(x => x.LessonId == lesson.Id && x.IsActive, ct),
        CurriculumUnit unit => await db.Topics.AnyAsync(x => x.UnitId == unit.Id && x.IsActive, ct),
        CurriculumTopic topic => await db.Topics.AnyAsync(x => x.ParentId == topic.Id && x.IsActive, ct),
        _ => false
    };

    private async Task ActiveParentAsync(object entity, CancellationToken ct)
    {
        var active = entity switch
        {
            CurriculumLesson { ExamCode: not null } lesson => await db.Exams.AnyAsync(x => x.Code == lesson.ExamCode && x.IsActive, ct),
            CurriculumUnit unit => ((CurriculumLesson)await LoadAsync(CurriculumKinds.Lessons, unit.LessonId, ct)).IsActive,
            CurriculumTopic topic => ((CurriculumUnit)await LoadAsync(CurriculumKinds.Units, topic.UnitId, ct)).IsActive
                && (topic.ParentId is null || ((CurriculumTopic)await LoadAsync(CurriculumKinds.Topics, topic.ParentId.Value, ct)).IsActive),
            _ => true
        };
        if (!active) throw Invalid("Önce üst kaydı etkinleştirin.");
    }

    /// <summary>Koçluk's copy: a new topic (and its sub topics) with the links, approved ones still approved; the old one is deactivated.</summary>
    private async Task<CurriculumTopic> CopyTopicAsync(CurriculumChanges changes, CurriculumTopic old, Guid lesson, Guid unit, Guid? parent,
        IReadOnlyCollection<CurriculumTopic> descendants, Guid user, CancellationToken ct)
    {
        var copy = Add(changes, CurriculumTopic.Create(Guid.NewGuid(), Manual, Guid.NewGuid().ToString("N"), lesson, unit, parent, old.Name, old.DisplayOrder, old.IsActive));
        old.SetActive(false);
        Track(changes, old);
        foreach (var link in await db.TopicOutcomes.Where(x => x.TopicId == old.Id).ToArrayAsync(ct))
        {
            var copied = TopicOutcome.Create(copy.Id, link.OutcomeId, link.Evidence);
            if (link.IsApproved) copied.Approve(user, clock.GetUtcNow().UtcDateTime);
            db.TopicOutcomes.Add(copied);
            changes.Upsert("topicOutcomes", new { copied.TopicId, copied.OutcomeId });
        }
        foreach (var child in descendants.Where(x => x.ParentId == old.Id)) await CopyTopicAsync(changes, child, lesson, unit, copy.Id, [], user, ct);
        return copy;
    }

    // ---------------------------------------------------------------- change tracking

    private T Add<T>(CurriculumChanges changes, T entity) where T : class
    {
        db.Add(entity);
        Track(changes, entity);
        return entity;
    }

    private static void Track(CurriculumChanges changes, object entity)
    {
        switch (entity)
        {
            case CurriculumExam x: changes.Upsert("exams", new { x.Id }); break;
            case OfficialEdition x: changes.Upsert("officialEditions", new { x.Id }); break;
            case OfficialTopic x: changes.Upsert("officialTopics", new { x.Id }); break;
            case CurriculumLesson x: changes.Upsert("lessons", new { x.Id }); break;
            case CurriculumUnit x: changes.Upsert("units", new { x.Id }); break;
            case CurriculumTopic x: changes.Upsert("topics", new { x.Id }); break;
            case CurriculumOutcome x: changes.Upsert("outcomes", new { x.Id }); break;
        }
    }

    /// <summary>A new link waiting for review; a rejected one with the same topic and outcome is reopened (links are never deleted).</summary>
    private async Task LinkAsync(CurriculumChanges changes, Guid topicId, Guid outcomeId, string evidence, CancellationToken ct)
    {
        var existing = await db.TopicOutcomes.SingleOrDefaultAsync(x => x.TopicId == topicId && x.OutcomeId == outcomeId, ct);
        if (existing is { IsRejected: false }) throw Invalid("Kazanım hedef konuda zaten var.");
        if (existing is null) db.TopicOutcomes.Add(TopicOutcome.Create(topicId, outcomeId, evidence));
        else existing.Reopen(evidence);
        changes.Upsert("topicOutcomes", new { TopicId = topicId, OutcomeId = outcomeId });
    }

    /// <summary>Decision 07.12.2026: a link is rejected, never deleted; Koçluk's duration shares point at it.</summary>
    private void Reject(CurriculumChanges changes, TopicOutcome link, Guid user)
    {
        link.Reject(user, clock.GetUtcNow().UtcDateTime);
        changes.Upsert("topicOutcomes", new { link.TopicId, link.OutcomeId });
    }

    private static string Evidence(string prefix, string reason)
    {
        var text = prefix + reason.Trim();
        return text.Length <= 2000 ? text : text[..2000];
    }

    private static Guid Required(Guid? id) => id is { } value && value != Guid.Empty ? value : throw Invalid("Üst kayıt seçin.");

    private static void Kind(string kind)
    {
        if (!CurriculumKinds.All.Contains(kind)) throw Invalid("Geçersiz müfredat türü.");
    }

    private static BusinessRuleException Invalid(string message) => new("Curriculum.Invalid", message);

    private static CurriculumConflictException Conflict(string message) => new("Curriculum.Stale", message);
}
