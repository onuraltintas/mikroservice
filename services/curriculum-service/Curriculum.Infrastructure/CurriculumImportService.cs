using System.Data;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Curriculum.Application;
using Curriculum.Domain;
using EduPlatform.Shared.Kernel.Exceptions;
using Microsoft.EntityFrameworkCore;

namespace Curriculum.Infrastructure;

/// <summary>
/// ADR-003 A4 (09.12.2026): bulk import of lessons, units and topics (with sub-topics and their study minutes) from a
/// <c>curriculum-tree/v1</c> package, previewed first and applied with the preview's fingerprint. Records are matched by
/// (source, sourceId); new ones are added inactive, existing ones keep their id and place (an import never moves a record
/// to another lesson, unit or parent, and never deactivates or deletes one). One transaction, one change set.
/// </summary>
public sealed partial class CurriculumImportService(CurriculumDbContext db, CurriculumChangeRecorder recorder, TimeProvider clock) : ICurriculumImports
{
    public const string Format = "curriculum-tree/v1";
    public const int MaxRecords = 20_000;
    private const int ListedChanges = 200;

    public async Task<CurriculumImportPreview> PreviewAsync(CurriculumImportPackage? package, CancellationToken ct) =>
        (await PlanAsync(package, ct)).Preview;

    public async Task<CurriculumImportResult> ApplyAsync(CurriculumImportRequest request, Guid user, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        var why = (request.Reason ?? "").Trim();
        if (why.Length is < 5 or > 500) throw Invalid("5–500 karakterlik işlem gerekçesi girin.");
        if (user == Guid.Empty) throw new BusinessRuleException("Authorization.Forbidden", "Müfredat yönetimi yalnız sistem yöneticisine açıktır.");
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);
        try
        {
            await db.Database.ExecuteSqlRawAsync("SET LOCAL lock_timeout = '3s'", ct);
            // The same lock as every tree edit: the plan below sees the tree no other edit is changing.
            await db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(4188, 200)", ct);
            var plan = await PlanAsync(request.Package, ct);
            if (!plan.Preview.CanApply) throw Invalid("Önizlemedeki sorunları düzeltin; sorunlu paket aktarılmaz.");
            if (string.IsNullOrEmpty(request.Fingerprint) || request.Fingerprint != plan.Preview.Fingerprint)
                throw new CurriculumConflictException("Curriculum.Stale", "Paket ya da müfredat önizlemeden sonra değişti. Yeniden önizleyin.");
            if (plan.Preview.TotalChanges == 0) return new CurriculumImportResult(plan.Preview, null);

            var changes = new CurriculumChanges();
            foreach (var step in plan.Steps) step(changes);
            await db.SaveChangesAsync(ct);
            var label = $"Toplu aktarım ({plan.Preview.Source}): {why}";
            var sequence = await recorder.RecordAsync(label.Length <= 500 ? label : label[..500], user, clock.GetUtcNow().UtcDateTime, changes, ct);
            await transaction.CommitAsync(ct);
            return new CurriculumImportResult(plan.Preview, sequence);
        }
        catch
        {
            db.ChangeTracker.Clear();
            throw;
        }
    }

    private sealed record Plan(CurriculumImportPreview Preview, IReadOnlyList<Action<CurriculumChanges>> Steps);

    private async Task<Plan> PlanAsync(CurriculumImportPackage? package, CancellationToken ct)
    {
        var issues = new List<CurriculumImportIssue>();
        var changes = new List<CurriculumImportChange>();
        var steps = new List<Action<CurriculumChanges>>();
        int[] lessons = [0, 0, 0], units = [0, 0, 0], topics = [0, 0, 0];

        if (package is null) throw Invalid("Aktarılacak paket boş.");
        if (package.Format != Format) issues.Add(new("format", $"Biçim \"{Format}\" olmalıdır."));
        var source = (package.Source ?? "").Trim();
        if (!SourcePattern().IsMatch(source)) issues.Add(new("source", "Kaynak 2–100 karakter; küçük harf, rakam, nokta ve tire."));
        var lessonList = package.Lessons ?? [];
        if (lessonList.Count is 0 or > 500) issues.Add(new("lessons", "1–500 ders gönderin."));
        var total = lessonList.Sum(l => 1 + (l?.Units ?? []).Sum(u => 1 + Count(u?.Topics)));
        if (total > MaxRecords) issues.Add(new("lessons", $"Bir pakette en çok {MaxRecords} kayıt olabilir."));
        if (issues.Count > 0) return Finish();

        var exams = (await db.Exams.AsNoTracking().Select(x => x.Code).ToListAsync(ct)).ToHashSet(StringComparer.Ordinal);
        var oldLessons = await db.Lessons.Where(x => x.Source == source).ToDictionaryAsync(x => x.SourceId, StringComparer.Ordinal, ct);
        var oldUnits = await db.Units.Where(x => x.Source == source).ToDictionaryAsync(x => x.SourceId, StringComparer.Ordinal, ct);
        var oldTopics = await db.Topics.Where(x => x.Source == source).ToDictionaryAsync(x => x.SourceId, StringComparer.Ordinal, ct);
        var seen = new Dictionary<string, HashSet<string>> { ["lesson"] = [], ["unit"] = [], ["topic"] = [] };

        for (var li = 0; li < lessonList.Count; li++)
        {
            var l = lessonList[li];
            var path = $"lessons[{li}]";
            if (l is null) { issues.Add(new(path, "Boş ders.")); continue; }
            if (!Unique("lesson", l.SourceId, path)) continue;
            var exam = string.IsNullOrWhiteSpace(l.ExamCode) ? null : CurriculumExam.NormalizeCode(l.ExamCode);
            if (exam is not null && !exams.Contains(exam)) { issues.Add(new(path + ".examCode", $"\"{exam}\" müfredatta tanımlı bir sınav değil.")); continue; }
            if (exam is null && l.Grade is null) { issues.Add(new(path, "Sınav dersi için sınav kodu, okul dersi için sınıf girin.")); continue; }
            var label = $"{l.Name}";
            Guid lessonId;
            if (oldLessons.TryGetValue(l.SourceId!, out var lesson))
            {
                lessonId = lesson.Id;
                var before = $"{lesson.Name} · {lesson.ExamCode ?? "-"} · {lesson.GradeNumber?.ToString() ?? "-"}";
                var after = $"{(l.Name ?? "").Trim()} · {exam ?? "-"} · {l.Grade?.ToString() ?? "-"}";
                if (!Try(path, () => CurriculumLesson.Create(Guid.NewGuid(), source, l.SourceId!, l.Name!, l.Grade, exam, null, false))) continue;
                if (before != after)
                {
                    Change("lesson", label, "Changed", before, after, lessons);
                    var (n, g, e) = (l.Name!, l.Grade, exam);
                    steps.Add(c => { lesson.Edit(n, g, e); c.Upsert("lessons", new { Id = lesson.Id }); });
                }
                else lessons[2]++;
            }
            else
            {
                CurriculumLesson? created = null;
                if (!Try(path, () => created = CurriculumLesson.Create(Guid.NewGuid(), source, l.SourceId!, l.Name!, l.Grade, exam, null, false))) continue;
                lessonId = created!.Id;
                Change("lesson", label, "New", null, $"{created.Name} · {exam ?? "-"} · {l.Grade?.ToString() ?? "-"}", lessons);
                steps.Add(c => { db.Lessons.Add(created); c.Upsert("lessons", new { Id = created.Id }); });
            }

            var unitList = l.Units ?? [];
            for (var ui = 0; ui < unitList.Count; ui++)
            {
                var u = unitList[ui];
                var upath = $"{path}.units[{ui}]";
                if (u is null) { issues.Add(new(upath, "Boş ünite.")); continue; }
                if (!Unique("unit", u.SourceId, upath)) continue;
                var ulabel = $"{label} / {u.Name}";
                Guid unitId;
                if (oldUnits.TryGetValue(u.SourceId!, out var unit))
                {
                    unitId = unit.Id;
                    if (unit.LessonId != lessonId) { issues.Add(new(upath, "Bu kaynak kimliği başka bir dersin ünitesi; aktarım kayıt taşımaz.")); continue; }
                    if (!Try(upath, () => CurriculumUnit.Create(Guid.NewGuid(), source, u.SourceId!, lessonId, u.Name!, u.Order, false))) continue;
                    var before = $"{unit.Name} · {unit.DisplayOrder?.ToString() ?? "-"}";
                    var after = $"{(u.Name ?? "").Trim()} · {u.Order?.ToString() ?? "-"}";
                    if (before != after)
                    {
                        Change("unit", ulabel, "Changed", before, after, units);
                        var (n, o) = (u.Name!, u.Order);
                        steps.Add(c => { unit.Edit(n, o); c.Upsert("units", new { Id = unit.Id }); });
                    }
                    else units[2]++;
                }
                else
                {
                    CurriculumUnit? created = null;
                    if (!Try(upath, () => created = CurriculumUnit.Create(Guid.NewGuid(), source, u.SourceId!, lessonId, u.Name!, u.Order, false))) continue;
                    unitId = created!.Id;
                    Change("unit", ulabel, "New", null, $"{created.Name} · {u.Order?.ToString() ?? "-"}", units);
                    steps.Add(c => { db.Units.Add(created); c.Upsert("units", new { Id = created.Id }); });
                }
                Topics(u.Topics, $"{upath}.topics", ulabel, lessonId, unitId, null);
            }
        }
        return Finish();

        void Topics(IReadOnlyList<CurriculumImportTopic?>? list, string prefix, string parentLabel, Guid lessonId, Guid unitId, Guid? parentId)
        {
            list ??= [];
            for (var ti = 0; ti < list.Count; ti++)
            {
                var t = list[ti];
                var tpath = $"{prefix}[{ti}]";
                if (t is null) { issues.Add(new(tpath, "Boş konu.")); continue; }
                if (!Unique("topic", t.SourceId, tpath)) continue;
                if (t.EstimatedMinutes is not null and not (>= 1 and <= CurriculumTopic.MaxTopicMinutes))
                { issues.Add(new(tpath + ".estimatedMinutes", $"Konu süresi 1–{CurriculumTopic.MaxTopicMinutes} dakika olmalıdır.")); continue; }
                if (t.YieldWeight is not null and not (>= 1 and <= 5)) { issues.Add(new(tpath + ".yieldWeight", "Verim ağırlığı 1–5 olmalıdır.")); continue; }
                var tlabel = $"{parentLabel} / {t.Name}";
                Guid topicId;
                if (oldTopics.TryGetValue(t.SourceId!, out var topic))
                {
                    topicId = topic.Id;
                    if (topic.LessonId != lessonId || topic.UnitId != unitId || topic.ParentId != parentId)
                    { issues.Add(new(tpath, "Bu kaynak kimliği ağaçta başka bir yerde; aktarım kayıt taşımaz.")); continue; }
                    if (!Try(tpath, () => CurriculumTopic.Create(Guid.NewGuid(), source, t.SourceId!, lessonId, unitId, parentId, t.Name!, t.Order, false))) continue;
                    var minutes = t.EstimatedMinutes ?? topic.EstimatedMinutes;
                    var weight = t.YieldWeight ?? topic.YieldWeight;
                    var before = $"{topic.Name} · {topic.DisplayOrder?.ToString() ?? "-"} · {topic.EstimatedMinutes?.ToString() ?? "-"} dk · {topic.YieldWeight}";
                    var after = $"{(t.Name ?? "").Trim()} · {t.Order?.ToString() ?? "-"} · {minutes?.ToString() ?? "-"} dk · {weight}";
                    if (before != after)
                    {
                        Change("topic", tlabel, "Changed", before, after, topics);
                        var (n, o) = (t.Name!, t.Order);
                        steps.Add(c => { topic.Edit(n, o); topic.SetStudy(minutes, weight); c.Upsert("topics", new { Id = topic.Id }); });
                    }
                    else topics[2]++;
                }
                else
                {
                    CurriculumTopic? created = null;
                    if (!Try(tpath, () =>
                        {
                            created = CurriculumTopic.Create(Guid.NewGuid(), source, t.SourceId!, lessonId, unitId, parentId, t.Name!, t.Order, false);
                            created.SetStudy(t.EstimatedMinutes, t.YieldWeight ?? CurriculumTopic.DefaultYieldWeight);
                        })) continue;
                    topicId = created!.Id;
                    Change("topic", tlabel, "New", null, $"{created.Name} · {t.Order?.ToString() ?? "-"} · {t.EstimatedMinutes?.ToString() ?? "-"} dk", topics);
                    steps.Add(c => { db.Topics.Add(created); c.Upsert("topics", new { Id = created.Id }); });
                }
                Topics(t.Children, $"{tpath}.children", tlabel, lessonId, unitId, topicId);
            }
        }

        bool Unique(string kind, string? sourceId, string path)
        {
            var id = sourceId?.Trim();
            if (string.IsNullOrEmpty(id) || id.Length > 100) { issues.Add(new(path + ".sourceId", "Kaynak kimliği 1–100 karakter olmalıdır.")); return false; }
            if (id != sourceId) { issues.Add(new(path + ".sourceId", "Kaynak kimliğinin başında ya da sonunda boşluk olamaz.")); return false; }
            if (!seen[kind].Add(id)) { issues.Add(new(path + ".sourceId", $"\"{id}\" pakette iki kez geçiyor.")); return false; }
            return true;
        }

        bool Try(string path, Action validate)
        {
            try { validate(); return true; }
            catch (BusinessRuleException e) { issues.Add(new(path, e.Message)); return false; }
        }

        void Change(string kind, string path, string action, string? before, string? after, int[] count)
        {
            count[action == "New" ? 0 : 1]++;
            changes.Add(new(kind, path, action, before, after));
        }

        Plan Finish()
        {
            var fingerprint = Fingerprint(package, changes, issues);
            var preview = new CurriculumImportPreview(fingerprint, source,
                new(lessons[0], lessons[1], lessons[2]), new(units[0], units[1], units[2]), new(topics[0], topics[1], topics[2]),
                issues.Take(200).ToArray(), changes.Take(ListedChanges).ToArray(), changes.Count, issues.Count == 0);
            return new Plan(preview, steps);
        }
    }

    private static int Count(IReadOnlyList<CurriculumImportTopic?>? topics) => (topics ?? []).Sum(t => t is null ? 1 : 1 + Count(t.Children));

    /// <summary>The package as sent and what it would change: a preview of another package or of a changed tree does not apply.</summary>
    private static string Fingerprint(CurriculumImportPackage? package, IReadOnlyList<CurriculumImportChange> changes, IReadOnlyList<CurriculumImportIssue> issues)
    {
        var text = JsonSerializer.Serialize(new { package, changes, issues = issues.Count });
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text))).ToLowerInvariant();
    }

    private static BusinessRuleException Invalid(string message) => new("Curriculum.Invalid", message);

    [GeneratedRegex("^[a-z0-9][a-z0-9.-]{1,99}$")]
    private static partial Regex SourcePattern();
}
