namespace Curriculum.Application;

// "Müfredat > Hedefler ve puan modelleri" (ADR-003 B2): the system admin manages the target catalog and the yearly score
// models here, no longer in Koçluk. Every write takes a 5–500 character reason and, for an edit, the fingerprint the
// record was shown with; it is written to the target audit. Targets are switched off, never deleted: students' goals in
// Koçluk keep pointing at their ids.

public sealed record TargetProgramDocument(string Fingerprint, TargetProgramResponse Data);

public sealed record TargetSchoolDocument(string Fingerprint, TargetSchoolResponse Data);

/// <summary>Create: UniversityName, Name, ScoreType required; ProgramCode, ProgramType, City optional. Edit: the admission data.</summary>
public sealed record TargetProgramSaveRequest(string Reason, string? Fingerprint = null, string? Name = null, string? FacultyName = null,
    decimal? MinimumScore = null, decimal? MaximumScore = null, int? Rank = null, int? Quota = null, int? Placed = null, int? Year = null,
    bool? IsActive = null, string? UniversityName = null, string? ProgramCode = null, string? ProgramType = null, string? ScoreType = null,
    string? City = null);

/// <summary>Create: Name, ProvinceId and DistrictId required (checked against the shared location directory).</summary>
public sealed record TargetSchoolSaveRequest(string Reason, string? Fingerprint = null, string? Name = null, decimal? MinimumScore = null,
    int? ScoreYear = null, bool? IsActive = null, string? ProvinceId = null, string? DistrictId = null);

public sealed record TargetStatusRequest(string Fingerprint, bool IsActive, string Reason);

public sealed record TargetAuditView(Guid Id, DateTime At, Guid By, string Action, string Kind, string EntityId, string Label, string Reason,
    string? Before, string? After);

public sealed record ScoreModelFileRequest(int Year, string Csv, string? Fingerprint = null, string? Reason = null);

public sealed record ScoreModelFileErrorView(int Line, string Message);

public sealed record ScoreModelPreviewItem(string ScoreType, string Name, decimal BaseScore, int Coefficients, int RankRows, bool Replaces,
    decimal UncertaintyShare, decimal? UncertaintyCap);

public sealed record ScoreModelPreview(string Fingerprint, int Year, IReadOnlyList<ScoreModelPreviewItem> Models, IReadOnlyList<ScoreModelFileErrorView> Errors);

public sealed record ScoreModelApplied(int Models, Guid UploadId);

public sealed record ScoreModelHistoryItem(Guid Id, Guid UploadId, int Year, string ScoreType, string Name, string Action, decimal BaseScore,
    int RankRows, int Coefficients, string? FileSha256, string? Reason, Guid ActorUserId, DateTime CreatedAt, bool IsCurrent);

public sealed record ScoreModelReasonRequest(string Reason);

public sealed record LocationProvince(string Id, string Name);

public sealed record LocationDistrict(string Id, string ProvinceId, string Name);

/// <summary>The shared province/district directory (Identity); schools are placed with its ids.</summary>
public interface ILocationDirectory
{
    Task<IReadOnlyList<LocationProvince>> ProvincesAsync(CancellationToken cancellationToken);
    Task<IReadOnlyList<LocationDistrict>> DistrictsAsync(string provinceId, CancellationToken cancellationToken);
}

public interface ITargetManagement
{
    Task<TargetProgramDocument> ProgramAsync(Guid id, CancellationToken cancellationToken);
    Task<TargetProgramDocument> SaveProgramAsync(Guid? id, TargetProgramSaveRequest request, Guid user, CancellationToken cancellationToken);
    Task<TargetProgramDocument> SetProgramActiveAsync(Guid id, TargetStatusRequest request, Guid user, CancellationToken cancellationToken);
    Task<TargetSchoolDocument> SchoolAsync(Guid id, CancellationToken cancellationToken);
    Task<TargetSchoolDocument> SaveSchoolAsync(Guid? id, TargetSchoolSaveRequest request, Guid user, CancellationToken cancellationToken);
    Task<TargetSchoolDocument> SetSchoolActiveAsync(Guid id, TargetStatusRequest request, Guid user, CancellationToken cancellationToken);
    Task<IReadOnlyList<TargetAuditView>> AuditAsync(string? kind, string? entityId, int limit, CancellationToken cancellationToken);
    string ScoreModelTemplate();
    Task<ScoreModelPreview> PreviewScoreModelsAsync(ScoreModelFileRequest request, CancellationToken cancellationToken);
    Task<ScoreModelApplied> ApplyScoreModelsAsync(ScoreModelFileRequest request, Guid user, CancellationToken cancellationToken);
    Task<IReadOnlyList<ScoreModelHistoryItem>> ScoreModelHistoryAsync(int? year, CancellationToken cancellationToken);
    Task<ScoreModelResponse> RestoreScoreModelAsync(Guid versionId, ScoreModelReasonRequest request, Guid user, CancellationToken cancellationToken);
    Task DeleteScoreModelAsync(int year, string scoreType, ScoreModelReasonRequest request, Guid user, CancellationToken cancellationToken);
}
