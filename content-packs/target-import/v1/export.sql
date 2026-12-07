-- content-packs/target-import/v1/export.sql (ADR-003 B2: targets and placement move to the curriculum service).
-- Run on the Koçluk database, read-only. Prints the target catalog (university programmes, LGS schools) and the yearly
-- score models with their versions as ONE line of JSON, every record with its Koçluk id. Students' targets are not exported.
--   PGOPTIONS='-c default_transaction_read_only=on' psql -X -qAt -v ON_ERROR_STOP=1 -d coaching_db -f export.sql > targets.json
\set ON_ERROR_STOP on
BEGIN TRANSACTION ISOLATION LEVEL REPEATABLE READ READ ONLY;
SELECT jsonb_build_object(
  'format', 'target-import/v1',
  'programs', (SELECT coalesce(jsonb_agg(to_jsonb(x) ORDER BY x."Id"), '[]'::jsonb) FROM (
    SELECT "Id", "Source", "SourceId", "Name", "City", "District", "ScoreType", "InstitutionType", "Language", "Field", "Quota", "Placed",
           "MinimumScore", "MaximumScore", "Rank", "Percentile", "Scholarship", "EducationType", "CatalogYear", "PlacementYear" AS "ScoreYear",
           "PlacementStage", "SourceUrl", "UpdatedAt", "IsActive", "InstitutionName" AS "UniversityName", "ProgramCode", "FacultyName",
           "Degree" AS "ProgramType"
    FROM coaching.target_catalog WHERE "CatalogType" = 'UniversityProgram') x),
  'schools', (SELECT coalesce(jsonb_agg(to_jsonb(x) ORDER BY x."Id"), '[]'::jsonb) FROM (
    SELECT "Id", "Source", "SourceId", "Name", "City", "District", "ScoreType", "InstitutionType", "Language", "Field", "Quota", "Placed",
           "MinimumScore", "MaximumScore", "Rank", "Percentile", "Scholarship", "EducationType", "CatalogYear", "PlacementYear" AS "ScoreYear",
           "PlacementStage", "SourceUrl", "UpdatedAt", "IsActive", "ProvinceId", "DistrictId"
    FROM coaching.target_catalog WHERE "CatalogType" = 'School') x),
  'scoreModels', (SELECT coalesce(jsonb_agg(to_jsonb(x) ORDER BY x."Id"), '[]'::jsonb) FROM (
    SELECT "Id", "Year", "ScoreType", "BaseScore", "DiplomaWeight", "CoefficientsJson", "RanksJson", "UncertaintyShare", "UncertaintyCap",
           "ImportedByUserId", "ImportedAt", "CreatedAt", "UpdatedAt"
    FROM coaching.score_models) x),
  'scoreModelVersions', (SELECT coalesce(jsonb_agg(to_jsonb(x) ORDER BY x."Id"), '[]'::jsonb) FROM (
    SELECT "Id", "UploadId", "Year", "ScoreType", "Action", "BaseScore", "DiplomaWeight", "CoefficientsJson", "RanksJson", "UncertaintyShare",
           "UncertaintyCap", "RankRows", "FileSha256", "Reason", "ActorUserId", "CreatedAt", "RestoredFromId"
    FROM coaching.score_model_versions) x)
)::text;
COMMIT;
