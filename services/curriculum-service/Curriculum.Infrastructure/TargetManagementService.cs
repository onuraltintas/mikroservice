using System.Data;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Curriculum.Application;
using Curriculum.Domain;
using EduPlatform.Shared.Kernel.Exceptions;
using Microsoft.EntityFrameworkCore;

namespace Curriculum.Infrastructure;

/// <summary>
/// Manages the targets module (ADR-003 B2; moved from Koçluk's KM7 screens): university programmes, LGS schools and the
/// yearly score models. One transaction per write under one advisory lock; every write leaves an audit row. Targets are
/// switched off, never deleted, because students' goals in Koçluk keep their ids.
/// </summary>
public sealed class TargetManagementService(CurriculumDbContext db, ILocationDirectory locations, TimeProvider clock) : ITargetManagement
{
    private static readonly JsonSerializerOptions Canonical = new(JsonSerializerDefaults.Web);

    // ---------------------------------------------------------------- programmes

    public async Task<TargetProgramDocument> ProgramAsync(Guid id, CancellationToken ct) =>
        ProgramDocument(await db.TargetPrograms.AsNoTracking().SingleOrDefaultAsync(x => x.Id == id, ct)
            ?? throw new KeyNotFoundException("Üniversite programı bulunamadı."));

    public async Task<TargetProgramDocument> SaveProgramAsync(Guid? id, TargetProgramSaveRequest r, Guid user, CancellationToken ct)
    {
        var reason = Reason(r.Reason);
        if (id is null)
        {
            if (r.Fingerprint is not null) throw Invalid("Yeni kayıtta parmak izi kullanılmaz.");
            var program = TargetUniversityProgram.CreateManual(r.UniversityName ?? "", r.Name ?? "", r.ProgramCode, r.FacultyName, r.ProgramType,
                ProgramScoreType(r.ScoreType) ?? throw Invalid("Puan türü seçin."), r.City);
            program.EditAdmin(program.Name, program.FacultyName, r.MinimumScore, r.MaximumScore, r.Rank, r.Quota, r.Placed, r.Year);
            return ProgramDocument(await WriteAsync("ProgramCreate", "Program", reason, user, null, async () =>
            {
                await SetActiveAsync(program, r.IsActive ?? false, ct);
                db.TargetPrograms.Add(program);
                return program;
            }, ProgramFingerprint, ProgramLabel, ct));
        }

        return ProgramDocument(await WriteAsync("ProgramUpdate", "Program", reason, user, r.Fingerprint, async () =>
        {
            var program = await LoadProgramAsync(id.Value, ct);
            program.EditAdmin(r.Name ?? program.Name, r.FacultyName, r.MinimumScore, r.MaximumScore, r.Rank, r.Quota, r.Placed, r.Year);
            if (r.IsActive is { } active) await SetActiveAsync(program, active, ct);
            return program;
        }, ProgramFingerprint, ProgramLabel, ct, id));
    }

    public async Task<TargetProgramDocument> SetProgramActiveAsync(Guid id, TargetStatusRequest r, Guid user, CancellationToken ct) =>
        ProgramDocument(await WriteAsync(r.IsActive ? "ProgramActivate" : "ProgramDeactivate", "Program", Reason(r.Reason), user, r.Fingerprint, async () =>
        {
            var program = await LoadProgramAsync(id, ct);
            await SetActiveAsync(program, r.IsActive, ct);
            return program;
        }, ProgramFingerprint, ProgramLabel, ct, id));

    private async Task SetActiveAsync(TargetUniversityProgram program, bool active, CancellationToken ct)
    {
        if (active && !program.IsActive && program.ProgramCode is not null
            && await db.TargetPrograms.AnyAsync(x => x.ProgramCode == program.ProgramCode && x.IsActive && x.Id != program.Id, ct))
            throw new CurriculumConflictException("Targets.InUse", "Aynı program kodu etkin başka bir programda var; önce onu pasife alın.");
        program.SetActive(active);
    }

    private async Task<TargetUniversityProgram> LoadProgramAsync(Guid id, CancellationToken ct) =>
        await db.TargetPrograms.SingleOrDefaultAsync(x => x.Id == id, ct) ?? throw new KeyNotFoundException("Üniversite programı bulunamadı.");

    private static TargetProgramDocument ProgramDocument(TargetUniversityProgram program) =>
        new(ProgramFingerprint(program), TargetReader.Program(program));

    private static string ProgramFingerprint(TargetUniversityProgram program)
    {
        var row = TargetReader.Program(program);
        return Hash(row with { MinimumScore = Canon(row.MinimumScore), MaximumScore = Canon(row.MaximumScore), Percentile = Canon(row.Percentile) });
    }

    private static string ProgramLabel(TargetUniversityProgram program) => $"{program.UniversityName}, {program.Name}";

    // ---------------------------------------------------------------- schools

    public async Task<TargetSchoolDocument> SchoolAsync(Guid id, CancellationToken ct) =>
        SchoolDocument(await db.TargetSchools.AsNoTracking().SingleOrDefaultAsync(x => x.Id == id, ct)
            ?? throw new KeyNotFoundException("Okul bulunamadı."));

    public async Task<TargetSchoolDocument> SaveSchoolAsync(Guid? id, TargetSchoolSaveRequest r, Guid user, CancellationToken ct)
    {
        var reason = Reason(r.Reason);
        if (id is null)
        {
            if (r.Fingerprint is not null) throw Invalid("Yeni kayıtta parmak izi kullanılmaz.");
            var (province, district) = await LocationAsync(r.ProvinceId, r.DistrictId, ct);
            var school = TargetSchool.Create("admin-manual", Guid.NewGuid().ToString("N"), r.Name ?? "", province.Name, district.Name, r.MinimumScore, r.ScoreYear);
            school.SetVerifiedLocation(province.Id, district.Id);
            school.SetActive(r.IsActive ?? false);
            return SchoolDocument(await WriteAsync("SchoolCreate", "School", reason, user, null, () =>
            {
                db.TargetSchools.Add(school);
                return Task.FromResult(school);
            }, SchoolFingerprint, SchoolLabel, ct));
        }

        if (r.ProvinceId is not null || r.DistrictId is not null) throw Invalid("Okulun yeri değiştirilemez; yeni okul ekleyip eskisini pasife alın.");
        return SchoolDocument(await WriteAsync("SchoolUpdate", "School", reason, user, r.Fingerprint, async () =>
        {
            var school = await LoadSchoolAsync(id.Value, ct);
            school.Edit(r.Name ?? school.Name, r.MinimumScore, r.ScoreYear);
            if (r.IsActive is { } active) school.SetActive(active);
            return school;
        }, SchoolFingerprint, SchoolLabel, ct, id));
    }

    public async Task<TargetSchoolDocument> SetSchoolActiveAsync(Guid id, TargetStatusRequest r, Guid user, CancellationToken ct) =>
        SchoolDocument(await WriteAsync(r.IsActive ? "SchoolActivate" : "SchoolDeactivate", "School", Reason(r.Reason), user, r.Fingerprint, async () =>
        {
            var school = await LoadSchoolAsync(id, ct);
            school.SetActive(r.IsActive);
            return school;
        }, SchoolFingerprint, SchoolLabel, ct, id));

    private async Task<(LocationProvince Province, LocationDistrict District)> LocationAsync(string? provinceId, string? districtId, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(provinceId) || string.IsNullOrWhiteSpace(districtId) || provinceId.Length > 20 || districtId.Length > 20)
            throw Invalid("İl ve ilçeyi birlikte seçin.");
        var provinces = (await locations.ProvincesAsync(ct)).Where(x => x.Id == provinceId).ToArray();
        var districts = (await locations.DistrictsAsync(provinceId, ct)).Where(x => x.Id == districtId && x.ProvinceId == provinceId).ToArray();
        if (provinces.Length != 1 || districts.Length != 1) throw Invalid("Ortak konum dizininden geçerli bir il ve ilçe seçin.");
        return (provinces[0], districts[0]);
    }

    private async Task<TargetSchool> LoadSchoolAsync(Guid id, CancellationToken ct) =>
        await db.TargetSchools.SingleOrDefaultAsync(x => x.Id == id, ct) ?? throw new KeyNotFoundException("Okul bulunamadı.");

    private static TargetSchoolDocument SchoolDocument(TargetSchool school) => new(SchoolFingerprint(school), TargetReader.School(school));

    private static string SchoolFingerprint(TargetSchool school)
    {
        var row = TargetReader.School(school);
        return Hash(row with { MinimumScore = Canon(row.MinimumScore), Percentile = Canon(row.Percentile) });
    }

    private static string SchoolLabel(TargetSchool school) => $"{school.Name}, {school.District}/{school.City}";

    // ---------------------------------------------------------------- audit

    public async Task<IReadOnlyList<TargetAuditView>> AuditAsync(string? kind, string? entityId, int limit, CancellationToken ct)
    {
        var query = db.TargetAudit.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(kind)) query = query.Where(x => x.Kind == kind);
        if (!string.IsNullOrWhiteSpace(entityId)) query = query.Where(x => x.EntityId == entityId);
        return await query.OrderByDescending(x => x.At).ThenBy(x => x.Id).Take(Math.Clamp(limit, 1, 500))
            .Select(x => new TargetAuditView(x.Id, x.At, x.By, x.Action, x.Kind, x.EntityId, x.Label, x.Reason, x.Before, x.After))
            .ToListAsync(ct);
    }

    // ---------------------------------------------------------------- score models

    public string ScoreModelTemplate() => ScoreModelFile.Template();

    public async Task<ScoreModelPreview> PreviewScoreModelsAsync(ScoreModelFileRequest request, CancellationToken ct)
    {
        var parsed = ScoreModelFile.Parse(request.Year, request.Csv);
        var existing = await db.ScoreModels.AsNoTracking().Where(x => x.Year == request.Year).Select(x => x.ScoreType).ToListAsync(ct);
        return new(parsed.Fingerprint, request.Year, parsed.Models.Select(x => new ScoreModelPreviewItem(x.ScoreType, ScoreModelRules.Get(x.ScoreType).Name,
                x.BaseScore, x.Coefficients.Count, x.Ranks.Count, existing.Contains(x.ScoreType), x.UncertaintyShare, x.UncertaintyCap)).ToArray(),
            parsed.Errors.Select(x => new ScoreModelFileErrorView(x.Line, x.Message)).ToArray());
    }

    public async Task<ScoreModelApplied> ApplyScoreModelsAsync(ScoreModelFileRequest request, Guid user, CancellationToken ct)
    {
        var parsed = ScoreModelFile.Parse(request.Year, request.Csv);
        if (!string.Equals(parsed.Fingerprint, request.Fingerprint, StringComparison.OrdinalIgnoreCase))
            throw new CurriculumConflictException("Targets.ScoreModelChanged", "Dosya önizlemeden sonra değişti; yeniden önizleyin.");
        if (parsed.Errors.Count > 0 || parsed.Models.Count == 0) throw Invalid("Dosyadaki hataları düzeltip yeniden yükleyin.");
        var reason = request.Reason is null ? "Puan modeli dosyası uygulandı." : Reason(request.Reason);
        var upload = Guid.NewGuid();
        await InTransactionAsync(user, async now =>
        {
            var types = parsed.Models.Select(x => x.ScoreType).ToArray();
            var existing = await db.ScoreModels.Where(x => x.Year == request.Year && types.Contains(x.ScoreType)).ToListAsync(ct);
            foreach (var model in parsed.Models)
            {
                var current = existing.SingleOrDefault(x => x.ScoreType == model.ScoreType);
                var before = current is null ? null : ModelFingerprint(current);
                if (current is null)
                    db.ScoreModels.Add(current = ScoreModel.Create(request.Year, model.ScoreType, model.BaseScore, model.DiplomaWeight, model.Coefficients,
                        model.Ranks, user, now, model.UncertaintyShare, model.UncertaintyCap));
                else current.Replace(model.BaseScore, model.DiplomaWeight, model.Coefficients, model.Ranks, user, now, model.UncertaintyShare, model.UncertaintyCap);
                db.ScoreModelVersions.Add(ScoreModelVersion.Of(current, upload, "Upload", parsed.Fingerprint, reason, user, now));
                db.TargetAudit.Add(TargetAuditEntry.Create(now, user, "ScoreModelUpload", "ScoreModel", $"{request.Year}:{model.ScoreType}",
                    ScoreModelRules.Get(model.ScoreType).Name, reason, before, ModelFingerprint(current)));
            }
        }, ct);
        return new(parsed.Models.Count, upload);
    }

    public async Task<IReadOnlyList<ScoreModelHistoryItem>> ScoreModelHistoryAsync(int? year, CancellationToken ct)
    {
        if (year is < 2018 or > 2100) throw Invalid("Yıl 2018 ile 2100 arasında olmalıdır.");
        var versions = await db.ScoreModelVersions.AsNoTracking().Where(x => year == null || x.Year == year)
            .OrderByDescending(x => x.CreatedAt).ThenBy(x => x.ScoreType).Take(500).ToListAsync(ct);
        var current = await db.ScoreModels.AsNoTracking().Where(x => year == null || x.Year == year).ToListAsync(ct);
        // The current version is the newest non-delete version whose content equals the stored model.
        var currentIds = current.Select(m => versions.Where(v => v.Year == m.Year && v.ScoreType == m.ScoreType && v.Action != "Delete"
                && v.CoefficientsJson == m.CoefficientsJson && v.RanksJson == m.RanksJson && v.BaseScore == m.BaseScore && v.DiplomaWeight == m.DiplomaWeight
                && v.UncertaintyShare == m.UncertaintyShare && v.UncertaintyCap == m.UncertaintyCap)
            .Select(v => (Guid?)v.Id).FirstOrDefault()).OfType<Guid>().ToHashSet();
        return versions.Select(x => new ScoreModelHistoryItem(x.Id, x.UploadId, x.Year, x.ScoreType, ScoreModelRules.Get(x.ScoreType).Name, x.Action,
            x.BaseScore, x.RankRows, x.Coefficients().Count, x.FileSha256, x.Reason, x.ActorUserId, x.CreatedAt, currentIds.Contains(x.Id))).ToArray();
    }

    public async Task<ScoreModelResponse> RestoreScoreModelAsync(Guid versionId, ScoreModelReasonRequest request, Guid user, CancellationToken ct)
    {
        var reason = Reason(request.Reason);
        ScoreModel? model = null;
        await InTransactionAsync(user, async now =>
        {
            var version = await db.ScoreModelVersions.SingleOrDefaultAsync(x => x.Id == versionId, ct)
                ?? throw new KeyNotFoundException("Puan modeli sürümü bulunamadı.");
            if (version.Action == "Delete") throw Invalid("Silme kaydı geri yüklenemez; silinmeden önceki yüklemeyi seçin.");
            model = await db.ScoreModels.SingleOrDefaultAsync(x => x.Year == version.Year && x.ScoreType == version.ScoreType, ct);
            var before = model is null ? null : ModelFingerprint(model);
            if (model is null)
                db.ScoreModels.Add(model = ScoreModel.Create(version.Year, version.ScoreType, version.BaseScore, version.DiplomaWeight, version.Coefficients(),
                    version.Ranks(), user, now, version.UncertaintyShare, version.UncertaintyCap));
            else model.Replace(version.BaseScore, version.DiplomaWeight, version.Coefficients(), version.Ranks(), user, now, version.UncertaintyShare,
                version.UncertaintyCap);
            db.ScoreModelVersions.Add(ScoreModelVersion.Of(model, Guid.NewGuid(), "Restore", version.FileSha256, reason, user, now, version.Id));
            db.TargetAudit.Add(TargetAuditEntry.Create(now, user, "ScoreModelRestore", "ScoreModel", $"{version.Year}:{version.ScoreType}",
                ScoreModelRules.Get(version.ScoreType).Name, reason, before, ModelFingerprint(model)));
        }, ct);
        return TargetReader.Model(model!);
    }

    public async Task DeleteScoreModelAsync(int year, string scoreType, ScoreModelReasonRequest request, Guid user, CancellationToken ct)
    {
        var reason = Reason(request.Reason);
        var type = ScoreModelRules.Normalize(scoreType) ?? throw Invalid("Bilinmeyen puan türü.");
        await InTransactionAsync(user, async now =>
        {
            var model = await db.ScoreModels.SingleOrDefaultAsync(x => x.Year == year && x.ScoreType == type, ct)
                ?? throw new KeyNotFoundException("Bu yıl ve puan türü için yüklü model yok.");
            db.ScoreModelVersions.Add(ScoreModelVersion.Of(model, Guid.NewGuid(), "Delete", null, reason, user, now));
            db.TargetAudit.Add(TargetAuditEntry.Create(now, user, "ScoreModelDelete", "ScoreModel", $"{year}:{type}", ScoreModelRules.Get(type).Name,
                reason, ModelFingerprint(model), null));
            db.ScoreModels.Remove(model);
        }, ct);
    }

    private static string ModelFingerprint(ScoreModel model) =>
        Hash(new { model.Year, model.ScoreType, BaseScore = Canon(model.BaseScore), DiplomaWeight = Canon(model.DiplomaWeight), model.CoefficientsJson,
            model.RanksJson, UncertaintyShare = Canon(model.UncertaintyShare), UncertaintyCap = Canon(model.UncertaintyCap) });

    // ---------------------------------------------------------------- shared

    /// <summary>One transaction: the fingerprint check (edits), the change, and its audit row.</summary>
    private async Task<T> WriteAsync<T>(string action, string kind, string reason, Guid user, string? fingerprint, Func<Task<T>> change,
        Func<T, string> fingerprintOf, Func<T, string> labelOf, CancellationToken ct, Guid? id = null) where T : TargetCatalogEntry
    {
        T? result = null;
        await InTransactionAsync(user, async now =>
        {
            string? before = null;
            if (id is { } existing)
            {
                var current = kind == "Program"
                    ? (TargetCatalogEntry?)await db.TargetPrograms.AsNoTracking().SingleOrDefaultAsync(x => x.Id == existing, ct)
                    : await db.TargetSchools.AsNoTracking().SingleOrDefaultAsync(x => x.Id == existing, ct);
                if (current is null) throw new KeyNotFoundException(kind == "Program" ? "Üniversite programı bulunamadı." : "Okul bulunamadı.");
                before = fingerprintOf((T)current);
                if (string.IsNullOrEmpty(fingerprint) || before != fingerprint)
                    throw new CurriculumConflictException("Targets.Stale", "Kayıt başka bir işlemde değişmiş. Güncel kaydı açıp yeniden deneyin.");
            }
            result = await change();
            db.TargetAudit.Add(TargetAuditEntry.Create(now, user, action, kind, result.Id.ToString(), labelOf(result), reason, before, fingerprintOf(result)));
        }, ct);
        return result!;
    }

    private async Task InTransactionAsync(Guid user, Func<DateTime, Task> action, CancellationToken ct)
    {
        if (user == Guid.Empty) throw new BusinessRuleException("Authorization.Forbidden", "Hedef yönetimi yalnız sistem yöneticisine açıktır.");
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);
        try
        {
            await db.Database.ExecuteSqlRawAsync("SET LOCAL lock_timeout = '3s'", ct);
            await db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(4188, 300)", ct);
            await action(clock.GetUtcNow().UtcDateTime);
            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
            db.ChangeTracker.Clear();
        }
        catch
        {
            db.ChangeTracker.Clear();
            throw;
        }
    }

    private static string Hash<T>(T value) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(value, Canonical)))).ToLowerInvariant();

    // numeric(12,5) pads the scale; equal values must give equal fingerprints.
    private static decimal? Canon(decimal? value) =>
        value is null ? null : decimal.Parse(value.Value.ToString("G29", CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);

    private static string Reason(string? reason) =>
        string.IsNullOrWhiteSpace(reason) || reason.Trim().Length is < 5 or > 500 ? throw Invalid("5–500 karakterlik işlem gerekçesi girin.") : reason.Trim();

    /// <summary>Programme score types as the catalog stores them (TYT, SAY, EA, SOZ, YDT); SÖZ, DİL and DIL are accepted.</summary>
    private static string? ProgramScoreType(string? value) => value?.Trim().ToUpperInvariant().Replace('Ö', 'O').Replace('İ', 'I') switch
    {
        null or "" => null, "TYT" => "TYT", "SAY" => "SAY", "EA" => "EA", "SOZ" => "SOZ", "DIL" or "YDT" => "YDT",
        _ => throw Invalid("Puan türü TYT, SAY, EA, SÖZ ya da DİL olmalıdır.")
    };

    private static BusinessRuleException Invalid(string message) => new("Targets.Invalid", message);
}
