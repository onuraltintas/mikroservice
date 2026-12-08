using System.Data;
using System.Globalization;
using Curriculum.Application;
using Curriculum.Domain;
using EduPlatform.Shared.Kernel.Exceptions;
using Microsoft.EntityFrameworkCore;

namespace Curriculum.Infrastructure;

/// <summary>
/// "Müfredat Yönetimi" tools moved from Koçluk (ADR-003, step 4b; CoachingCatalogAdminToolsService): the topic–outcome link
/// review queue, outcome sources, YKS scopes and bulk status. Koçluk's rules for curriculum data only; two of its checks read
/// Koçluk's own records and stay there (a link with duration shares, an exam session students aim for). Links are rejected,
/// never deleted (07.12.2026). Every write is one transaction under the same lock as the tree edits and records one change set
/// whose summary is the action and the reason.
/// </summary>
public sealed class CurriculumToolsService(CurriculumDbContext db, CurriculumChangeRecorder recorder, TimeProvider clock) : ICurriculumTools
{
    private static readonly string[] YksExams = ["TYT", "AYT", "YDT"];
    private static readonly CurriculumYksTestCode[] KnownTestCodes =
    [
        new("TYT.TUR", "TYT", "TYT Türkçe"), new("TYT.MAT", "TYT", "TYT Temel Matematik"), new("TYT.TAR", "TYT", "TYT Tarih"),
        new("TYT.GEO", "TYT", "TYT Coğrafya"), new("TYT.FEL", "TYT", "TYT Felsefe"), new("TYT.DIN", "TYT", "TYT Din Kültürü ve Ahlak Bilgisi"),
        new("TYT.FIZ", "TYT", "TYT Fizik"), new("TYT.KIM", "TYT", "TYT Kimya"), new("TYT.BIO", "TYT", "TYT Biyoloji"),
        new("AYT.MAT", "AYT", "AYT Matematik"), new("AYT.FEN", "AYT", "AYT Fen Bilimleri"),
        new("AYT.EDESOS1", "AYT", "AYT Türk Dili ve Edebiyatı–Sosyal Bilimler-1"), new("AYT.SOS2", "AYT", "AYT Sosyal Bilimler-2"),
        new("YDT.EN", "YDT", "YDT İngilizce")
    ];

    // ---------------------------------------------------------------- topic–outcome links

    public async Task<CurriculumLinkPage> LinksAsync(CurriculumLinkQuery q, CancellationToken ct)
    {
        var status = string.IsNullOrWhiteSpace(q.Status) ? "pending" : q.Status.Trim().ToLowerInvariant();
        if (status is not ("pending" or "approved" or "rejected" or "all") || q.Page is < 1 or > 100000 || q.PageSize is < 1 or > 500
            || q.Search?.Length > 200 || q.Source?.Length > 100 || q.ExamCode?.Length > 20 || q.LessonId == Guid.Empty)
            throw Invalid("Filtreleri ve sayfayı kontrol edin.");
        var exam = string.IsNullOrWhiteSpace(q.ExamCode) ? null : CurriculumExam.NormalizeCode(q.ExamCode);
        var lessonId = q.LessonId;
        var source = string.IsNullOrWhiteSpace(q.Source) ? null : q.Source;
        var query = from m in db.TopicOutcomes.AsNoTracking()
                    join t in db.Topics on m.TopicId equals t.Id
                    join l in db.Lessons on t.LessonId equals l.Id
                    join o in db.Outcomes on m.OutcomeId equals o.Id
                    where (status == "all" || (status == "pending" && !m.IsApproved && !m.IsRejected) || (status == "approved" && m.IsApproved)
                           || (status == "rejected" && m.IsRejected))
                          && (exam == null || l.ExamCode == exam) && (lessonId == null || l.Id == lessonId) && (source == null || t.Source == source)
                    select new LinkRow
                    {
                        TopicId = m.TopicId, OutcomeId = m.OutcomeId, TopicName = t.Name, LessonName = l.Name, ExamCode = l.ExamCode, OutcomeCode = o.Code,
                        OutcomeText = o.Name, Evidence = m.Evidence, Source = t.Source, IsApproved = m.IsApproved, IsRejected = m.IsRejected,
                        ReviewedAt = m.ReviewedAt, DisplayOrder = o.DisplayOrder
                    };
        query = query.WhereContains(q.Search, x => x.TopicName, x => x.OutcomeText, x => x.OutcomeCode, x => x.LessonName);
        var total = await query.CountAsync(ct);
        var rows = await query.OrderBy(x => x.LessonName).ThenBy(x => x.TopicName).ThenBy(x => x.TopicId).ThenBy(x => x.DisplayOrder).ThenBy(x => x.OutcomeId)
            .Skip((q.Page - 1) * q.PageSize).Take(q.PageSize).ToArrayAsync(ct);
        var paths = await TopicPathsAsync(rows.Select(x => x.TopicId), ct);
        return new(rows.Select(x => new CurriculumLinkRow(x.TopicId, paths[x.TopicId].Path, x.LessonName, x.ExamCode, x.OutcomeId, x.OutcomeCode, x.OutcomeText,
            x.Evidence, x.Source, x.IsRejected ? "rejected" : x.IsApproved ? "approved" : "pending", x.ReviewedAt)).ToArray(), total);
    }

    private sealed class LinkRow
    {
        public Guid TopicId { get; init; }
        public Guid OutcomeId { get; init; }
        public string TopicName { get; init; } = "";
        public string LessonName { get; init; } = "";
        public string? ExamCode { get; init; }
        public string OutcomeCode { get; init; } = "";
        public string OutcomeText { get; init; } = "";
        public string Evidence { get; init; } = "";
        public string Source { get; init; } = "";
        public bool IsApproved { get; init; }
        public bool IsRejected { get; init; }
        public DateTime? ReviewedAt { get; init; }
        public int DisplayOrder { get; init; }
    }

    public async Task<IReadOnlyList<string>> LinkSourcesAsync(CancellationToken ct) =>
        await (from m in db.TopicOutcomes join t in db.Topics on m.TopicId equals t.Id select t.Source).Distinct().OrderBy(x => x).ToArrayAsync(ct);

    public async Task<CurriculumBatchResult> ReviewLinksAsync(CurriculumLinkReviewRequest r, Guid user, CancellationToken ct)
    {
        var decision = r.Decision?.Trim().ToLowerInvariant();
        if (decision is not ("approve" or "unapprove" or "reject")) throw Invalid("Karar onayla, onayı kaldır ya da reddet olmalıdır.");
        if (r.Items is null || r.Items.Count is < 1 or > 500 || r.Items.Any(x => x is null || x.TopicId == Guid.Empty || x.OutcomeId == Guid.Empty))
            throw Invalid("1–500 bağlantı seçin.");
        var label = decision switch { "approve" => "Bağlantı onayı", "unapprove" => "Bağlantı onayı kaldırma", _ => "Bağlantı reddi" };
        return await WriteAsync(r.Reason, user, label, async changes =>
        {
            var skipped = new List<CurriculumSkip>();
            var changed = 0;
            var now = clock.GetUtcNow().UtcDateTime;
            foreach (var key in r.Items.Distinct())
            {
                var link = await db.TopicOutcomes.SingleOrDefaultAsync(x => x.TopicId == key.TopicId && x.OutcomeId == key.OutcomeId, ct);
                string? skip = link switch
                {
                    null => "Bağlantı bulunamadı.",
                    { IsApproved: true } when decision == "approve" => "Bağlantı zaten onaylı.",
                    { IsApproved: false } when decision == "unapprove" => "Bağlantı onaylı değil.",
                    { IsRejected: true } when decision == "reject" => "Bağlantı zaten reddedilmiş.",
                    _ => null
                };
                if (skip is not null) { skipped.Add(new(key.TopicId, key.OutcomeId, skip)); continue; }
                switch (decision)
                {
                    case "approve": link!.Approve(user, now); break;
                    case "unapprove": link!.Unapprove(user, now); break;
                    default: link!.Reject(user, now); break;
                }
                changes.Upsert("topicOutcomes", new { key.TopicId, key.OutcomeId });
                changed++;
            }
            return (changed, skipped);
        }, ct);
    }

    public async Task<IReadOnlyList<CurriculumOutcomeTopic>> OutcomeTopicsAsync(Guid outcomeId, CancellationToken ct)
    {
        if (!await db.Outcomes.AnyAsync(x => x.Id == outcomeId, ct)) throw new KeyNotFoundException("Kazanım bulunamadı.");
        var links = await db.TopicOutcomes.AsNoTracking().Where(x => x.OutcomeId == outcomeId).ToArrayAsync(ct);
        var paths = await TopicPathsAsync(links.Select(x => x.TopicId), ct);
        return links.Select(x => new CurriculumOutcomeTopic(x.TopicId, paths[x.TopicId].Path, x.Status, paths[x.TopicId].IsActive))
            .OrderBy(x => x.Status == "rejected").ThenBy(x => x.TopicPath, StringComparer.Create(CultureInfo.GetCultureInfo("tr-TR"), false)).ToArray();
    }

    // ---------------------------------------------------------------- outcome sources

    public async Task<CurriculumOutcomeSourceView> OutcomeSourceAsync(Guid outcomeId, CancellationToken ct) =>
        await SourceViewAsync(await db.Outcomes.AsNoTracking().SingleOrDefaultAsync(x => x.Id == outcomeId, ct) ?? throw new KeyNotFoundException("Kazanım bulunamadı."), ct);

    public async Task<CurriculumOutcomeSourceView> SaveOutcomeSourceAsync(Guid outcomeId, CurriculumOutcomeSourceRequest r, Guid user, CancellationToken ct)
    {
        // Same text rules as a stored source id (OutcomeSource.Create), checked before the transaction.
        var wanted = (r.SourceIds ?? []).Select(x => OutcomeSource.Create(Guid.NewGuid(), Guid.NewGuid(), x?.Source ?? "", x?.SourceId ?? ""))
            .Select(x => new CurriculumSourceId(x.Source, x.SourceId)).ToArray();
        if (wanted.Length > 50) throw Invalid("En fazla 50 kaynak kimliği girin.");
        if (wanted.Distinct().Count() != wanted.Length) throw Invalid("Aynı kaynak kimliği birden fazla kez girilmiş.");
        CurriculumOutcome? outcome = null;
        var result = await WriteAsync(r.Reason, user, "Kazanım kaynağı", async changes =>
        {
            outcome = await db.Outcomes.SingleOrDefaultAsync(x => x.Id == outcomeId, ct) ?? throw new KeyNotFoundException("Kazanım bulunamadı.");
            var urlBefore = outcome.SourceUrl;
            outcome.SetSourceUrl(r.SourceUrl);
            var changed = urlBefore != outcome.SourceUrl ? 1 : 0;
            if (changed > 0) changes.Upsert("outcomes", new { outcome.Id });
            var current = await db.OutcomeSources.Where(x => x.OutcomeId == outcomeId).ToArrayAsync(ct);
            foreach (var gone in current.Where(x => !wanted.Contains(new(x.Source, x.SourceId))))
            {
                db.OutcomeSources.Remove(gone);
                changes.Delete("outcomeSources", new { gone.Id });
                changed++;
            }
            foreach (var id in wanted.Where(w => !current.Any(x => x.Source == w.Source && x.SourceId == w.SourceId)))
            {
                if (await db.OutcomeSources.AnyAsync(x => x.Source == id.Source && x.SourceId == id.SourceId && x.OutcomeId != outcomeId, ct))
                    throw Conflict($"“{id.Source} / {id.SourceId}” kaynak kimliği başka bir kazanımda kullanılıyor.");
                var added = OutcomeSource.Create(Guid.NewGuid(), outcomeId, id.Source, id.SourceId);
                db.OutcomeSources.Add(added);
                changes.Upsert("outcomeSources", new { added.Id });
                changed++;
            }
            return (changed, Array.Empty<CurriculumSkip>());
        }, ct);
        return await SourceViewAsync(outcome!, ct) with { ChangeSet = result.ChangeSet };
    }

    private async Task<CurriculumOutcomeSourceView> SourceViewAsync(CurriculumOutcome outcome, CancellationToken ct) => new(outcome.Id, outcome.SourceKind, outcome.SourceUrl,
        await db.OutcomeSources.AsNoTracking().Where(x => x.OutcomeId == outcome.Id).OrderBy(x => x.Source).ThenBy(x => x.SourceId)
            .Select(x => new CurriculumSourceId(x.Source, x.SourceId)).ToArrayAsync(ct));

    // ---------------------------------------------------------------- YKS scopes

    public async Task<IReadOnlyList<CurriculumYksTestCode>> YksTestCodesAsync(CancellationToken ct)
    {
        var data = await db.YksScopes.AsNoTracking().Select(x => new { x.TestCode, x.ExamCode }).Distinct().ToArrayAsync(ct);
        return KnownTestCodes.Concat(data.Where(x => KnownTestCodes.All(k => k.Code != x.TestCode)).Select(x => new CurriculumYksTestCode(x.TestCode, x.ExamCode, x.TestCode)))
            .OrderBy(x => Array.IndexOf(YksExams, x.ExamCode)).ThenBy(x => Array.FindIndex(KnownTestCodes, k => k.Code == x.Code) is var i and >= 0 ? i : 999)
            .ThenBy(x => x.Code).ToArray();
    }

    public async Task<CurriculumYksScopeView> YksScopesAsync(Guid topicId, CancellationToken ct)
    {
        if (!await db.Topics.AnyAsync(x => x.Id == topicId, ct)) throw new KeyNotFoundException("Konu bulunamadı.");
        return new(await ScopesAsync(topicId, ct));
    }

    private async Task<CurriculumYksScopeItem[]> ScopesAsync(Guid topicId, CancellationToken ct) =>
        (await db.YksScopes.AsNoTracking().Where(x => x.TopicId == topicId).ToArrayAsync(ct))
            .OrderBy(x => Array.IndexOf(YksExams, x.ExamCode)).ThenBy(x => x.ScoreType).ThenBy(x => x.TestCode)
            .Select(x => new CurriculumYksScopeItem(x.ScoreType, x.TestCode, x.ExamCode, x.ForeignLanguage, x.ExcludedOutcomeIds)).ToArray();

    public async Task<CurriculumExamSessionsView> ExamSessionsAsync(Guid examId, CancellationToken ct)
    {
        var exam = await db.Exams.AsNoTracking().FirstOrDefaultAsync(x => x.Id == examId, ct) ?? throw new KeyNotFoundException("Sınav bulunamadı.");
        var sessions = await db.ExamSessions.AsNoTracking().Where(x => x.ExamId == examId).OrderBy(x => x.Date)
            .Select(x => new CurriculumExamSessionView(x.Id, x.Date, x.Label, x.ApplicationStart, x.ApplicationEnd)).ToListAsync(ct);
        return new CurriculumExamSessionsView(exam.Id, exam.Code, sessions);
    }

    public async Task<CurriculumExamSessionsView> SaveExamSessionsAsync(Guid examId, CurriculumExamSessionsRequest r, Guid user, CancellationToken ct)
    {
        if (r.Sessions is null || r.Sessions.Count > 50 || r.Sessions.Any(x => x is null)) throw Invalid("En fazla 50 sınav oturumu girin.");
        var result = await WriteAsync(r.Reason, user, "Sınav oturumları", async changes =>
        {
            if (!await db.Exams.AnyAsync(x => x.Id == examId, ct)) throw new KeyNotFoundException("Sınav bulunamadı.");
            var current = await db.ExamSessions.Where(x => x.ExamId == examId).ToListAsync(ct);
            var kept = r.Sessions.Where(x => x.Id is not null).Select(x => x.Id!.Value).ToHashSet();
            if (kept.Any(id => current.All(c => c.Id != id))) throw Invalid("Bu sınavda olmayan bir oturum düzenlenemez.");
            var changed = 0;
            foreach (var gone in current.Where(c => !kept.Contains(c.Id)))
            {
                db.ExamSessions.Remove(gone);
                changes.Delete("examSessions", new { gone.Id });
                changed++;
            }
            // Removed first, so a kept sitting may take a freed date or label.
            await db.SaveChangesAsync(ct);
            foreach (var input in r.Sessions)
            {
                if (input.Id is { } id)
                {
                    var session = current.Single(c => c.Id == id);
                    if ((session.Date, session.Label, session.ApplicationStart, session.ApplicationEnd)
                        == (input.Date, (input.Label ?? "").Trim(), input.ApplicationStart, input.ApplicationEnd)) continue;
                    session.Update(input.Date, input.Label ?? "", input.ApplicationStart, input.ApplicationEnd);
                    changes.Upsert("examSessions", new { session.Id });
                }
                else
                {
                    var added = CurriculumExamSession.Create(Guid.NewGuid(), examId, input.Date, input.Label ?? "", input.ApplicationStart, input.ApplicationEnd);
                    db.ExamSessions.Add(added);
                    changes.Upsert("examSessions", new { added.Id });
                }
                changed++;
            }
            return (changed, (IReadOnlyList<CurriculumSkip>)[]);
        }, ct);
        return await ExamSessionsAsync(examId, ct) with { ChangeSet = result.ChangeSet };
    }

    public async Task<CurriculumYksScopeView> SaveYksScopesAsync(Guid topicId, CurriculumYksScopeRequest r, Guid user, CancellationToken ct)
    {
        if (r.Scopes is null || r.Scopes.Count > 30 || r.Scopes.Any(x => x is null)) throw Invalid("En fazla 30 YKS kapsamı girin.");
        var codes = await YksTestCodesAsync(ct);
        var wanted = r.Scopes.Select(s =>
        {
            var score = NormalizeScore(s.ScoreType) ?? throw Invalid("Puan türü TYT, SAY, EA, SÖZ ya da DİL olmalıdır.");
            var exam = s.ExamCode?.Trim().ToUpperInvariant() ?? "";
            if (!YksExams.Contains(exam)) throw Invalid("Oturum TYT, AYT ya da YDT olmalıdır.");
            var test = s.TestCode?.Trim().ToUpperInvariant() ?? "";
            if (codes.All(x => x.Code != test || x.ExamCode != exam)) throw Invalid("Bilinen bir YKS testi seçin.");
            var language = exam == "YDT" ? "English" : null;
            var excluded = (s.ExcludedOutcomeIds ?? []).Distinct().ToArray();
            YksScope.Create(topicId == Guid.Empty ? Guid.NewGuid() : topicId, exam, score, test, language, "doğrulama", excluded); // the planner's rules
            return (Score: score, Test: test, Exam: exam, Language: language, Excluded: excluded);
        }).ToArray();
        if (wanted.Select(x => (x.Score, x.Test)).Distinct().Count() != wanted.Length) throw Invalid("Aynı puan türü ve test bir kez seçilmelidir.");
        var result = await WriteAsync(r.Reason, user, "YKS kapsamı", async changes =>
        {
            if (!await db.Topics.AnyAsync(x => x.Id == topicId, ct)) throw new KeyNotFoundException("Konu bulunamadı.");
            var linked = await db.TopicOutcomes.Where(x => x.TopicId == topicId && !x.IsRejected).Select(x => x.OutcomeId).ToArrayAsync(ct);
            if (wanted.SelectMany(x => x.Excluded).Any(x => !linked.Contains(x))) throw Invalid("Kapsam dışı bırakılan kazanımlar bu konuya bağlı olmalıdır.");
            var current = await db.YksScopes.Where(x => x.TopicId == topicId).ToArrayAsync(ct);
            var changed = 0;
            foreach (var gone in current.Where(c => !wanted.Any(w => w.Score == c.ScoreType && w.Test == c.TestCode && w.Exam == c.ExamCode)))
            {
                db.YksScopes.Remove(gone);
                changes.Delete("yksScopes", new { gone.TopicId, gone.ScoreType, gone.TestCode });
                changed++;
            }
            foreach (var w in wanted)
            {
                var existing = current.SingleOrDefault(c => c.ScoreType == w.Score && c.TestCode == w.Test && c.ExamCode == w.Exam);
                if (existing is not null)
                {
                    if (existing.ExcludedOutcomeIds.SequenceEqual(w.Excluded.Order())) continue;
                    existing.ExcludeOutcomes(w.Excluded);
                    changes.Upsert("yksScopes", new { existing.TopicId, existing.ScoreType, existing.TestCode });
                    changed++;
                    continue;
                }
                if (current.Any(c => c.ScoreType == w.Score && c.TestCode == w.Test))
                    throw Invalid("Aynı puan türü ve testi farklı oturumla kaydetmek için önce eski kapsamı kaldırın.");
                var scope = YksScope.Create(topicId, w.Exam, w.Score, w.Test, w.Language, r.Reason.Trim(), w.Excluded);
                db.YksScopes.Add(scope);
                changes.Upsert("yksScopes", new { scope.TopicId, scope.ScoreType, scope.TestCode });
                changed++;
            }
            return (changed, Array.Empty<CurriculumSkip>());
        }, ct);
        return new(await ScopesAsync(topicId, ct), result.ChangeSet);
    }

    private static string? NormalizeScore(string? value) => value?.Trim().ToUpperInvariant().Replace('Ö', 'O').Replace('İ', 'I') switch
    {
        "TYT" => "TYT", "SAY" => "SAY", "EA" => "EA", "SOZ" => "SOZ", "DIL" => "DIL", _ => null
    };

    // ---------------------------------------------------------------- bulk status

    public async Task<CurriculumBatchResult> BulkStatusAsync(CurriculumBulkStatusRequest r, Guid user, CancellationToken ct)
    {
        if (r.Kind is not (CurriculumKinds.Exams or CurriculumKinds.Lessons or CurriculumKinds.Units or CurriculumKinds.Topics or CurriculumKinds.Outcomes))
            throw Invalid("Geçerli kayıt türü seçin.");
        if (r.Ids is null || r.Ids.Count is < 1 or > 500 || r.Ids.Any(x => x == Guid.Empty)) throw Invalid("1–500 kayıt seçin.");
        return await WriteAsync(r.Reason, user, r.Active ? "Toplu etkinleştirme" : "Toplu pasife alma", async changes =>
        {
            var skipped = new List<CurriculumSkip>();
            var changed = 0;
            void Changed(object entity) { Track(changes, entity); changed++; }
            foreach (var id in await OrderedAsync(r.Kind, r.Ids.Distinct().ToArray(), ct))
            {
                var entity = await FindAsync(r.Kind, id, ct);
                if (entity is null) { skipped.Add(new(id, null, "Kayıt bulunamadı.")); continue; }
                var before = changed;
                if (r.Active)
                {
                    if (!await ParentActiveAsync(entity, ct)) { skipped.Add(new(id, null, "Üst kayıt pasif. Önce üst kaydı etkinleştirin.")); continue; }
                    if (SetActive(entity, true)) Changed(entity);
                    await db.SaveChangesAsync(ct);
                    if (r.IncludeDescendants) await DescendAsync(entity, true, Changed, ct);
                    if (changed == before) skipped.Add(new(id, null, "Kayıt zaten etkin."));
                }
                else
                {
                    if (r.IncludeDescendants) await DescendAsync(entity, false, Changed, ct);
                    else if (await ActiveChildrenAsync(entity, ct))
                    {
                        skipped.Add(new(id, null, "Etkin alt kayıtları var. “Alt kayıtlarıyla birlikte” seçin ya da önce alt kayıtları pasife alın."));
                        continue;
                    }
                    if (SetActive(entity, false)) Changed(entity);
                    await db.SaveChangesAsync(ct);
                    if (r.IncludeDescendants) await ArchiveOrphanOutcomesAsync(entity, Changed, ct);
                    if (changed == before) skipped.Add(new(id, null, "Kayıt zaten pasif."));
                }
            }
            return (changed, (IReadOnlyList<CurriculumSkip>)skipped);
        }, ct);
    }

    /// <summary>Parents first: upper topics before sub topics.</summary>
    private async Task<Guid[]> OrderedAsync(string kind, Guid[] ids, CancellationToken ct)
    {
        if (kind != CurriculumKinds.Topics) return ids;
        var roots = await db.Topics.AsNoTracking().Where(x => ids.Contains(x.Id) && x.ParentId == null).Select(x => x.Id).ToArrayAsync(ct);
        return ids.OrderBy(x => roots.Contains(x) ? 0 : 1).ToArray();
    }

    private async Task<object?> FindAsync(string kind, Guid id, CancellationToken ct) => kind switch
    {
        CurriculumKinds.Exams => await db.Exams.SingleOrDefaultAsync(x => x.Id == id, ct),
        CurriculumKinds.Lessons => await db.Lessons.SingleOrDefaultAsync(x => x.Id == id, ct),
        CurriculumKinds.Units => await db.Units.SingleOrDefaultAsync(x => x.Id == id, ct),
        CurriculumKinds.Topics => await db.Topics.SingleOrDefaultAsync(x => x.Id == id, ct),
        _ => await db.Outcomes.SingleOrDefaultAsync(x => x.Id == id, ct)
    };

    private static bool SetActive(object entity, bool active)
    {
        switch (entity)
        {
            case CurriculumExam e when e.IsActive != active: e.SetActive(active); return true;
            case CurriculumLesson l when l.IsActive != active: l.SetActive(active); return true;
            case CurriculumUnit u when u.IsActive != active: u.SetActive(active); return true;
            case CurriculumTopic t when t.IsActive != active: t.SetActive(active); return true;
            case CurriculumOutcome o when o.IsArchived == active: o.SetArchived(!active); return true;
            default: return false;
        }
    }

    private static void Track(CurriculumChanges changes, object entity)
    {
        switch (entity)
        {
            case CurriculumExam x: changes.Upsert("exams", new { x.Id }); break;
            case CurriculumLesson x: changes.Upsert("lessons", new { x.Id }); break;
            case CurriculumUnit x: changes.Upsert("units", new { x.Id }); break;
            case CurriculumTopic x: changes.Upsert("topics", new { x.Id }); break;
            case CurriculumOutcome x: changes.Upsert("outcomes", new { x.Id }); break;
        }
    }

    private async Task<bool> ParentActiveAsync(object entity, CancellationToken ct) => entity switch
    {
        CurriculumLesson { ExamCode: not null } l => await db.Exams.AnyAsync(x => x.Code == l.ExamCode && x.IsActive, ct),
        CurriculumUnit u => await db.Lessons.AnyAsync(x => x.Id == u.LessonId && x.IsActive, ct),
        CurriculumTopic t => await db.Units.AnyAsync(x => x.Id == t.UnitId && x.IsActive, ct)
            && (t.ParentId == null || await db.Topics.AnyAsync(x => x.Id == t.ParentId && x.IsActive, ct)),
        _ => true
    };

    private async Task<bool> ActiveChildrenAsync(object entity, CancellationToken ct) => entity switch
    {
        CurriculumExam exam => await db.Lessons.AnyAsync(x => x.ExamCode == exam.Code && x.IsActive, ct),
        CurriculumLesson l => await db.Units.AnyAsync(x => x.LessonId == l.Id && x.IsActive, ct),
        CurriculumUnit u => await db.Topics.AnyAsync(x => x.UnitId == u.Id && x.IsActive, ct),
        CurriculumTopic t => await db.Topics.AnyAsync(x => x.ParentId == t.Id && x.IsActive, ct),
        _ => false
    };

    private async Task<object[]> ChildrenAsync(object entity, CancellationToken ct) => entity switch
    {
        CurriculumExam exam => await db.Lessons.Where(x => x.ExamCode == exam.Code).ToArrayAsync(ct),
        CurriculumLesson l => await db.Units.Where(x => x.LessonId == l.Id).ToArrayAsync(ct),
        CurriculumUnit u => await db.Topics.Where(x => x.UnitId == u.Id && x.ParentId == null).ToArrayAsync(ct),
        CurriculumTopic t => await db.Topics.Where(x => x.ParentId == t.Id).ToArrayAsync(ct),
        _ => []
    };

    /// <summary>
    /// Koçluk's order: activation goes down parents first and unarchives a leaf topic's linked outcomes; deactivation goes
    /// children first (outcomes are archived afterwards, only when no active topic links to them).
    /// </summary>
    private async Task DescendAsync(object entity, bool active, Action<object> changed, CancellationToken ct)
    {
        var children = await ChildrenAsync(entity, ct);
        if (active)
        {
            foreach (var child in children) if (SetActive(child, true)) changed(child);
            await db.SaveChangesAsync(ct);
            foreach (var child in children) await DescendAsync(child, true, changed, ct);
            if (entity is CurriculumTopic topic && children.Length == 0)
            {
                var outcomes = await db.Outcomes.Where(o => o.IsArchived && db.TopicOutcomes.Any(m => m.OutcomeId == o.Id && m.TopicId == topic.Id && !m.IsRejected))
                    .ToArrayAsync(ct);
                foreach (var outcome in outcomes) { outcome.SetArchived(false); changed(outcome); }
                await db.SaveChangesAsync(ct);
            }
            return;
        }
        foreach (var child in children) await DescendAsync(child, false, changed, ct);
        foreach (var child in children) if (SetActive(child, false)) changed(child);
        await db.SaveChangesAsync(ct);
    }

    private async Task ArchiveOrphanOutcomesAsync(object root, Action<object> changed, CancellationToken ct)
    {
        IQueryable<CurriculumTopic> branch = root switch
        {
            CurriculumExam e => db.Topics.Where(t => db.Lessons.Any(l => l.Id == t.LessonId && l.ExamCode == e.Code)),
            CurriculumLesson l => db.Topics.Where(t => t.LessonId == l.Id),
            CurriculumUnit u => db.Topics.Where(t => t.UnitId == u.Id),
            CurriculumTopic t => db.Topics.Where(x => x.Id == t.Id || x.ParentId == t.Id),
            _ => db.Topics.Where(_ => false)
        };
        var links = db.TopicOutcomes.Where(m => !m.IsRejected);
        var outcomes = await db.Outcomes.Where(o => !o.IsArchived
            && links.Any(m => m.OutcomeId == o.Id && branch.Any(t => t.Id == m.TopicId))
            && !links.Any(m => m.OutcomeId == o.Id && db.Topics.Any(t => t.Id == m.TopicId && t.IsActive))).ToArrayAsync(ct);
        foreach (var outcome in outcomes) { outcome.SetArchived(true); changed(outcome); }
        await db.SaveChangesAsync(ct);
    }

    // ---------------------------------------------------------------- curriculum versions (Koçluk's CoachingCurriculumService)

    public async Task<IReadOnlyList<CurriculumVersionView>> VersionsAsync(CancellationToken ct)
    {
        var versions = await db.Versions.AsNoTracking().OrderByDescending(x => x.ValidFromYear).ThenBy(x => x.Code).ToArrayAsync(ct);
        var counts = await db.Lessons.Where(x => x.CurriculumVersionId != null).GroupBy(x => x.CurriculumVersionId!.Value)
            .Select(x => new { x.Key, Count = x.Count() }).ToDictionaryAsync(x => x.Key, x => x.Count, ct);
        return versions.Select(x => View(x, counts.GetValueOrDefault(x.Id))).ToArray();
    }

    public async Task<CurriculumVersionView> CreateVersionAsync(CurriculumVersionCreateRequest r, Guid user, CancellationToken ct)
    {
        var version = CurriculumVersion.Create(Guid.NewGuid(), r.Code, r.Name, r.VersionLabel, r.ValidFromYear, r.ValidToYear, r.Source, r.SourceUrl, false);
        if (r.LessonIds is null || r.LessonIds.Count is < 1 or > 500 || r.LessonIds.Distinct().Count() != r.LessonIds.Count)
            throw Invalid("1-500 farklı ders seçin.");
        var result = await WriteAsync(r.Reason, user, "Ders programı ekleme", async changes =>
        {
            if (await db.Versions.AnyAsync(x => x.Code == version.Code, ct)) throw Invalid("Program kodu zaten var.");
            var ids = r.LessonIds.ToArray();
            var lessons = await db.Lessons.Where(x => ids.Contains(x.Id)).ToArrayAsync(ct);
            if (lessons.Length != ids.Length || lessons.Any(x => x.CurriculumVersionId.HasValue))
                throw Invalid("Yalnız henüz program sürümüne bağlanmamış dersler seçilebilir. Yeni sürüm için yeni ders kayıtları kullanın.");
            db.Versions.Add(version);
            changes.Upsert("versions", new { version.Id });
            foreach (var lesson in lessons)
            {
                lesson.AssignVersion(version.Id);
                changes.Upsert("lessons", new { lesson.Id });
            }
            return (1 + lessons.Length, Array.Empty<CurriculumSkip>());
        }, ct);
        return View(version, r.LessonIds.Count) with { ChangeSet = result.ChangeSet };
    }

    public async Task<CurriculumVersionView> PublishVersionAsync(Guid id, CurriculumVersionPublishRequest r, Guid user, CancellationToken ct)
    {
        CurriculumVersion? version = null;
        var lessonCount = 0;
        var result = await WriteAsync(r.Reason, user, r.IsPublished ? "Ders programı yayını" : "Ders programı yayından kaldırma", async changes =>
        {
            version = await db.Versions.SingleOrDefaultAsync(x => x.Id == id, ct) ?? throw new KeyNotFoundException("Program sürümü bulunamadı.");
            lessonCount = await db.Lessons.CountAsync(x => x.CurriculumVersionId == id, ct);
            if (View(version, lessonCount).Fingerprint != r.Fingerprint) throw new CurriculumConflictException("Curriculum.Stale", "Program sürümü başka bir işlemde değişti. Yeniden yükleyin.");
            if (r.IsPublished && !await db.Lessons.AnyAsync(x => x.CurriculumVersionId == id && x.IsActive, ct))
                throw Invalid("Yayınlamak için en az bir aktif ders gereklidir.");
            if (version.IsPublished == r.IsPublished) return (0, Array.Empty<CurriculumSkip>());
            version.SetPublished(r.IsPublished);
            changes.Upsert("versions", new { version.Id });
            return (1, Array.Empty<CurriculumSkip>());
        }, ct);
        return View(version!, lessonCount) with { ChangeSet = result.ChangeSet };
    }

    private static CurriculumVersionView View(CurriculumVersion x, int lessons)
    {
        var fingerprint = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(
            System.Text.Json.JsonSerializer.Serialize(new { x, lessons }))))[..32];
        return new(x.Id, x.Code, x.Name, x.VersionLabel, x.ValidFromYear, x.ValidToYear, x.Source, x.SourceUrl, x.IsPublished, lessons, fingerprint);
    }

    // ---------------------------------------------------------------- ADR-003 A4a: duration estimates (from Koçluk's outcome catalog)

    public async Task<CurriculumEstimatesView> EstimatesAsync(Guid outcomeId, CancellationToken ct)
    {
        if (!await db.Outcomes.AnyAsync(x => x.Id == outcomeId, ct)) throw new KeyNotFoundException("Kazanım bulunamadı.");
        var estimates = await db.DurationEstimates.AsNoTracking().Where(x => x.OutcomeId == outcomeId).OrderByDescending(x => x.Number).ToListAsync(ct);
        var ids = estimates.Select(x => x.Id).ToArray();
        var shares = await db.TopicOutcomeShares.AsNoTracking().Where(x => ids.Contains(x.EstimateId)).ToListAsync(ct);
        var paths = await TopicPathsAsync(shares.Select(x => x.TopicId), ct);
        return new CurriculumEstimatesView(outcomeId, estimates.Select(e => new CurriculumEstimateView(e.Id, e.Number, e.LearningMinutes, e.PracticeMinutes,
            e.CheckMinutes, e.Method, e.Confidence, e.Evidence, e.ReviewedAt, e.IsPublished,
            shares.Where(x => x.EstimateId == e.Id).OrderBy(x => paths.GetValueOrDefault(x.TopicId).Path, StringComparer.Create(CultureInfo.GetCultureInfo("tr-TR"), false))
                .Select(x => new CurriculumEstimateShareView(x.TopicId, paths.GetValueOrDefault(x.TopicId).Path ?? "", x.LearningMinutes, x.PracticeMinutes,
                    x.CheckMinutes, x.ScopeDescription)).ToArray())).ToArray());
    }

    public async Task<CurriculumEstimatesView> CreateEstimateAsync(Guid outcomeId, CurriculumEstimateRequest r, Guid user, CancellationToken ct)
    {
        var evidence = (r?.Evidence ?? "").Trim();
        if (evidence.Length is < 5 or > 2000) throw Invalid("5–2000 karakterlik süre kanıtı girin.");
        if (r!.TopicShares is { } inputs && (inputs.Count is < 1 or > 100 || inputs.Any(x => x is null)))
            throw Invalid("1–100 konu payı girin.");
        var result = await WriteAsync(r.Reason, user, "Süre tahmini", async changes =>
        {
            if (!await db.Outcomes.AnyAsync(x => x.Id == outcomeId, ct)) throw new KeyNotFoundException("Kazanım bulunamadı.");
            var number = (await db.DurationEstimates.Where(x => x.OutcomeId == outcomeId).MaxAsync(x => (int?)x.Number, ct) ?? 0) + 1;
            var estimate = OutcomeDurationEstimate.Create(Guid.NewGuid(), outcomeId, number, r.LearningMinutes, r.PracticeMinutes, r.CheckMinutes,
                OutcomeDurationEstimate.ReviewedStudy, r.Confidence ?? "", evidence, user, clock.GetUtcNow().UtcDateTime, isPublished: false);
            IReadOnlyList<TopicOutcomeShare> shares = [];
            if (r.TopicShares is { } given)
                shares = given.Select(x => TopicOutcomeShare.Create(x.TopicId, outcomeId, estimate.Id, x.LearningMinutes, x.PracticeMinutes,
                    x.CheckMinutes, x.ScopeDescription ?? "")).ToArray();
            else
            {
                // The latest published estimate's split, rescaled to the new minutes.
                var latest = await db.DurationEstimates.AsNoTracking().Where(x => x.OutcomeId == outcomeId && x.IsPublished)
                    .OrderByDescending(x => x.Number).FirstOrDefaultAsync(ct);
                var previous = latest is null ? [] : await db.TopicOutcomeShares.AsNoTracking().Where(x => x.EstimateId == latest.Id).ToListAsync(ct);
                if (previous.Count > 0) shares = OutcomeScopeBudget.Rebase(estimate, previous);
            }
            if (shares.Count > 0 || r.TopicShares is not null) OutcomeScopeBudget.Validate(estimate, shares, await ApprovedTopicsAsync(outcomeId, ct));
            db.DurationEstimates.Add(estimate);
            db.TopicOutcomeShares.AddRange(shares);
            await db.SaveChangesAsync(ct);
            changes.Upsert("durationEstimates", new { estimate.Id });
            foreach (var share in shares) changes.Upsert("topicOutcomeShares", new { share.TopicId, share.OutcomeId, share.EstimateId });
            return (1, (IReadOnlyList<CurriculumSkip>)[]);
        }, ct);
        return await EstimatesAsync(outcomeId, ct) with { ChangeSet = result.ChangeSet };
    }

    public async Task<CurriculumEstimatesView> SetEstimatePublicationAsync(Guid outcomeId, Guid estimateId, CurriculumEstimatePublicationRequest r,
        Guid user, CancellationToken ct)
    {
        var result = await WriteAsync(r?.Reason, user, r!.IsPublished ? "Süre yayımlama" : "Süre yayından kaldırma", async changes =>
        {
            var estimate = await db.DurationEstimates.FirstOrDefaultAsync(x => x.Id == estimateId && x.OutcomeId == outcomeId, ct)
                ?? throw new KeyNotFoundException("Süre sürümü bu kazanıma ait değil.");
            if (estimate.IsPublished == r.IsPublished) return (0, (IReadOnlyList<CurriculumSkip>)[]);
            if (r.IsPublished)
            {
                var approved = await ApprovedTopicsAsync(outcomeId, ct);
                if (approved.Count == 0) throw Invalid("Yayın için en az bir konu eşleştirmesi onaylanmalıdır.");
                var shares = await db.TopicOutcomeShares.AsNoTracking().Where(x => x.EstimateId == estimate.Id).ToListAsync(ct);
                if (shares.Count > 0) OutcomeScopeBudget.Validate(estimate, shares, approved);
                else if (await db.TopicOutcomeShares.AnyAsync(x => x.OutcomeId == outcomeId, ct))
                    throw Invalid("Bu kazanım için konu kapsamı süre payları gereklidir.");
                // The same outcome code of another programme of the same exam, subject and years must not be published too.
                var outcome = await db.Outcomes.AsNoTracking().FirstAsync(x => x.Id == outcomeId, ct);
                var edition = await db.OfficialEditions.AsNoTracking().FirstAsync(x => x.Id == outcome.EditionId, ct);
                var overlap = await (from o in db.Outcomes join e in db.OfficialEditions on o.EditionId equals e.Id
                    join d in db.DurationEstimates on o.Id equals d.OutcomeId
                    where o.Code == outcome.Code && e.Id != edition.Id && e.ExamCode == edition.ExamCode && e.SubjectName == edition.SubjectName
                        && e.AcademicYearStart <= edition.AcademicYearEnd && e.AcademicYearEnd >= edition.AcademicYearStart && d.IsPublished
                    select d.Id).AnyAsync(ct);
                if (overlap) throw Invalid("Aynı eğitim yılında başka program sürümünün kazanımı yayında; program kapsamlarını ayırın.");
                estimate.Publish();
            }
            else estimate.Withdraw();
            changes.Upsert("durationEstimates", new { estimate.Id });
            return (1, (IReadOnlyList<CurriculumSkip>)[]);
        }, ct);
        return await EstimatesAsync(outcomeId, ct) with { ChangeSet = result.ChangeSet };
    }

    /// <summary>The active topics with an approved link to the outcome (a split covers exactly these).</summary>
    private async Task<HashSet<Guid>> ApprovedTopicsAsync(Guid outcomeId, CancellationToken ct) =>
        (await (from link in db.TopicOutcomes join topic in db.Topics on link.TopicId equals topic.Id
            where link.OutcomeId == outcomeId && link.IsApproved && topic.IsActive select link.TopicId).ToListAsync(ct)).ToHashSet();

    // ---------------------------------------------------------------- topic study fields

    public async Task<CurriculumBatchResult> PatchTopicsAsync(CurriculumTopicPatchRequest r, Guid user, CancellationToken ct)
    {
        if (r?.Items is null || r.Items.Count is < 1 or > 200 || r.Items.Any(x => x is null || x.Id == Guid.Empty)
            || r.Items.Select(x => x.Id).Distinct().Count() != r.Items.Count)
            throw Invalid("1–200 farklı konu seçin.");
        if (r.Items.Any(x => x.EstimatedMinutes is < 1 or > CurriculumTopic.MaxTopicMinutes || x.YieldWeight is < 1 or > 5
                || (x.EstimatedMinutes is null && x.YieldWeight is null)))
            throw Invalid($"Konu süresi 1–{CurriculumTopic.MaxTopicMinutes} dakika, sınav ağırlığı 1–5 aralığında olmalıdır.");
        return await WriteAsync(r.Reason, user, "Konu süresi ve ağırlığı", async changes =>
        {
            var skipped = new List<CurriculumSkip>(); var changed = 0;
            var ids = r.Items.Select(x => x.Id).ToArray();
            var topics = await db.Topics.Where(x => ids.Contains(x.Id)).ToDictionaryAsync(x => x.Id, ct);
            foreach (var item in r.Items)
            {
                if (!topics.TryGetValue(item.Id, out var topic)) { skipped.Add(new(item.Id, null, "Konu bulunamadı.")); continue; }
                if (topic.EstimatedMinutes != item.ExpectedMinutes || topic.YieldWeight != item.ExpectedYieldWeight)
                { skipped.Add(new(item.Id, null, "Konu bu arada değişti; yeniden açın.")); continue; }
                var minutes = item.EstimatedMinutes ?? topic.EstimatedMinutes; var weight = item.YieldWeight ?? topic.YieldWeight;
                if (minutes == topic.EstimatedMinutes && weight == topic.YieldWeight) continue;
                topic.SetStudy(minutes, weight);
                changes.Upsert("topics", new { topic.Id });
                changed++;
            }
            return (changed, (IReadOnlyList<CurriculumSkip>)skipped);
        }, ct);
    }

    // ---------------------------------------------------------------- quality report (from Koçluk's catalog tools)

    public static readonly string[] QualityIssues = ["noMinutes", "noOutcomes", "noYksScope", "inactiveParent", "pendingLinks"];

    public static string IssueLabel(string issue) => issue switch
    {
        "noMinutes" => "Süresi yok", "noOutcomes" => "Kazanımı yok", "noYksScope" => "YKS kapsamı yok",
        "inactiveParent" => "Üst kaydı pasif", "pendingLinks" => "Onay bekleyen bağlantı", _ => issue
    };

    public Task<CurriculumQualityReport> QualityAsync(string? examCode, Guid? lessonId, string? issue, int page, int pageSize, CancellationToken ct) =>
        QualityAsync(examCode, lessonId, issue, page, pageSize, all: false, ct);

    private async Task<CurriculumQualityReport> QualityAsync(string? examCode, Guid? lessonId, string? issue, int page, int pageSize, bool all,
        CancellationToken ct)
    {
        if ((!string.IsNullOrEmpty(issue) && !QualityIssues.Contains(issue)) || page is < 1 or > 100000 || pageSize is < 1 or > 500
            || lessonId == Guid.Empty || examCode?.Length > 20)
            throw Invalid("Sorun türünü, filtreleri ve sayfayı kontrol edin.");
        var exam = string.IsNullOrWhiteSpace(examCode) ? null : CurriculumExam.NormalizeCode(examCode);
        var topics = from t in db.Topics.AsNoTracking() join l in db.Lessons on t.LessonId equals l.Id
                     where (exam == null || l.ExamCode == exam) && (lessonId == null || l.Id == lessonId)
                     select new { Topic = t, Lesson = l };
        var leaves = topics.Where(x => !db.Topics.Any(c => c.ParentId == x.Topic.Id));
        var links = db.TopicOutcomes.Where(m => !m.IsRejected);
        var issues = new Dictionary<string, IQueryable<QualityRaw>>
        {
            ["noMinutes"] = leaves.Where(x => x.Topic.EstimatedMinutes == null).Select(x => new QualityRaw { TopicId = x.Topic.Id, LessonId = x.Lesson.Id }),
            ["noOutcomes"] = leaves.Where(x => !links.Any(m => m.TopicId == x.Topic.Id)).Select(x => new QualityRaw { TopicId = x.Topic.Id, LessonId = x.Lesson.Id }),
            ["noYksScope"] = leaves.Where(x => x.Lesson.ExamCode != null && YksExams.Contains(x.Lesson.ExamCode)
                && !db.YksScopes.Any(s => s.TopicId == x.Topic.Id)).Select(x => new QualityRaw { TopicId = x.Topic.Id, LessonId = x.Lesson.Id }),
            ["inactiveParent"] = topics.Where(x => x.Topic.IsActive && (!x.Lesson.IsActive || !db.Units.Any(u => u.Id == x.Topic.UnitId && u.IsActive)
                || (x.Topic.ParentId != null && !db.Topics.Any(p => p.Id == x.Topic.ParentId && p.IsActive))))
                .Select(x => new QualityRaw { TopicId = x.Topic.Id, LessonId = x.Lesson.Id }),
            ["pendingLinks"] = topics.Where(x => links.Any(m => m.TopicId == x.Topic.Id && !m.IsApproved))
                .Select(x => new QualityRaw { TopicId = x.Topic.Id, LessonId = x.Lesson.Id })
        };
        var counts = new Dictionary<string, int>(); var perLesson = new Dictionary<Guid, Dictionary<string, int>>();
        foreach (var (name, query) in issues)
        {
            var grouped = await query.GroupBy(x => x.LessonId).Select(g => new { g.Key, Count = g.Count() }).ToArrayAsync(ct);
            counts[name] = grouped.Sum(x => x.Count);
            foreach (var g in grouped)
                (perLesson.TryGetValue(g.Key, out var d) ? d : perLesson[g.Key] = QualityIssues.ToDictionary(x => x, _ => 0))[name] = g.Count;
        }
        var lessonIds = perLesson.Keys.ToArray();
        var lessons = await db.Lessons.AsNoTracking().Where(x => lessonIds.Contains(x.Id)).ToArrayAsync(ct);
        var tr = StringComparer.Create(CultureInfo.GetCultureInfo("tr-TR"), false);
        var byLesson = lessons.OrderBy(x => x.ExamCode ?? "~").ThenBy(x => x.Name, tr)
            .Select(x => new CurriculumQualityLesson(x.Id, x.Name, x.ExamCode, perLesson[x.Id])).ToArray();
        IQueryable<QualityItemRaw>? items = null;
        foreach (var (name, query) in issues.Where(x => string.IsNullOrEmpty(issue) || x.Key == issue))
        {
            var named = query.Select(x => new QualityItemRaw { TopicId = x.TopicId, Issue = name });
            items = items is null ? named : items.Concat(named);
        }
        var total = await items!.CountAsync(ct);
        var ordered = items!.OrderBy(x => x.Issue).ThenBy(x => x.TopicId);
        var raw = all ? await ordered.Take(50000).ToArrayAsync(ct) : await ordered.Skip((page - 1) * pageSize).Take(pageSize).ToArrayAsync(ct);
        var paths = await TopicPathsAsync(raw.Select(x => x.TopicId), ct);
        var list = raw.Select(x => new CurriculumQualityItem(x.TopicId, paths.GetValueOrDefault(x.TopicId).Path ?? "", x.Issue))
            .OrderBy(x => Array.IndexOf(QualityIssues, x.Issue)).ThenBy(x => x.TopicPath, tr).ToArray();
        return new CurriculumQualityReport(counts, byLesson, list, total);
    }

    public async Task<byte[]> QualityCsvAsync(string? examCode, Guid? lessonId, string? issue, CancellationToken ct)
    {
        var report = await QualityAsync(examCode, lessonId, issue, 1, 500, all: true, ct);
        var text = new System.Text.StringBuilder("Sorun;Konu yolu;Konu kimliği\n");
        foreach (var item in report.Items) text.Append(Csv(IssueLabel(item.Issue))).Append(';').Append(Csv(item.TopicPath)).Append(';').Append(item.TopicId).Append('\n');
        return System.Text.Encoding.UTF8.GetPreamble().Concat(System.Text.Encoding.UTF8.GetBytes(text.ToString())).ToArray();
    }

    // Formula-looking cells are prefixed so spreadsheets do not run them.
    private static string Csv(string value)
    {
        if (value.Length > 0 && "=+-@".Contains(value[0])) value = "'" + value;
        return value.Contains(';') || value.Contains('"') || value.Contains('\n') ? "\"" + value.Replace("\"", "\"\"") + "\"" : value;
    }

    private sealed class QualityRaw { public Guid TopicId { get; init; } public Guid LessonId { get; init; } }
    private sealed class QualityItemRaw { public Guid TopicId { get; init; } public string Issue { get; init; } = ""; }

    // ---------------------------------------------------------------- shared

    private async Task<Dictionary<Guid, (string Path, bool IsActive)>> TopicPathsAsync(IEnumerable<Guid> topicIds, CancellationToken ct)
    {
        var ids = topicIds.Distinct().ToArray();
        var topics = await db.Topics.AsNoTracking().Where(x => ids.Contains(x.Id)).ToListAsync(ct);
        var parentIds = topics.Where(x => x.ParentId.HasValue).Select(x => x.ParentId!.Value).Except(ids).ToArray();
        topics.AddRange(await db.Topics.AsNoTracking().Where(x => parentIds.Contains(x.Id)).ToListAsync(ct));
        var unitIds = topics.Select(x => x.UnitId).Distinct().ToArray();
        var units = await db.Units.AsNoTracking().Where(x => unitIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, ct);
        var lessonIds = units.Values.Select(x => x.LessonId).Distinct().ToArray();
        var lessons = await db.Lessons.AsNoTracking().Where(x => lessonIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, ct);
        var byId = topics.ToDictionary(x => x.Id);
        string Lesson(CurriculumLesson l) => l.Name + (l.GradeNumber.HasValue ? $", {l.GradeNumber}. sınıf" : "") + (l.ExamCode is null ? "" : ", " + l.ExamCode);
        string Path(CurriculumTopic t)
        {
            var unit = units[t.UnitId];
            var upper = t.ParentId is { } p && byId.TryGetValue(p, out var parent) ? " / " + parent.Name : "";
            return $"{Lesson(lessons[unit.LessonId])} / {unit.Name}{upper} / {t.Name}";
        }
        return ids.Where(byId.ContainsKey).ToDictionary(id => id, id => (Path(byId[id]), byId[id].IsActive));
    }

    /// <summary>One batch: one transaction under the tree's lock, one change set (none when nothing changed).</summary>
    private async Task<CurriculumBatchResult> WriteAsync(string? reason, Guid user, string action,
        Func<CurriculumChanges, Task<(int Changed, IReadOnlyList<CurriculumSkip> Skipped)>> operation, CancellationToken ct)
    {
        var why = (reason ?? "").Trim();
        if (why.Length is < 5 or > 500) throw Invalid("5–500 karakterlik işlem gerekçesi girin.");
        if (user == Guid.Empty) throw new BusinessRuleException("Authorization.Forbidden", "Müfredat yönetimi yalnız sistem yöneticisine açıktır.");
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);
        try
        {
            await db.Database.ExecuteSqlRawAsync("SET LOCAL lock_timeout = '3s'", ct);
            await db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(4188, 200)", ct);
            var changes = new CurriculumChanges();
            var (changed, skipped) = await operation(changes);
            await db.SaveChangesAsync(ct);
            var label = $"{action}: {why}";
            var sequence = await recorder.RecordAsync(label.Length <= 500 ? label : label[..500], user, clock.GetUtcNow().UtcDateTime, changes, ct);
            await transaction.CommitAsync(ct);
            return new(changed, skipped, sequence);
        }
        catch
        {
            db.ChangeTracker.Clear();
            throw;
        }
    }

    private static BusinessRuleException Invalid(string message) => new("Curriculum.Invalid", message);

    private static CurriculumConflictException Conflict(string message) => new("Curriculum.InUse", message);
}
