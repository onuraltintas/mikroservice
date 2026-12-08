-- content-packs/target-import/v1/import.sql (ADR-003 B2: targets and placement move to the curriculum service).
-- Run on the curriculum database; the export arrives on standard input:
--   psql -X -v ON_ERROR_STOP=1 -d curriculum -f import.sql < targets.json
-- One transaction. Inserts the records with their Koçluk ids and updates the ones that differ; never deletes. Afterwards
-- every exported row must exist unchanged, or nothing is kept. A second run with the same file changes nothing.
\set ON_ERROR_STOP on
BEGIN;
SET LOCAL lock_timeout = '10s';
CREATE TEMP TABLE target_import_doc (doc text) ON COMMIT DROP;
\copy target_import_doc (doc) FROM pstdin WITH (FORMAT csv, QUOTE E'\x01', DELIMITER E'\x02')
CREATE TEMP TABLE target_import_json ON COMMIT DROP AS SELECT doc::jsonb AS j FROM target_import_doc WHERE doc <> '';
DO $$
BEGIN
  IF (SELECT count(*) FROM target_import_json) <> 1
     OR (SELECT j ->> 'format' FROM target_import_json) IS DISTINCT FROM 'target-import/v1' THEN
    RAISE EXCEPTION 'target-import/v1: standard input is not one target-import/v1 export (run psql -f import.sql < targets.json)';
  END IF;
END $$;
LOCK TABLE curriculum.target_programs, curriculum.target_schools, curriculum.score_models, curriculum.score_model_versions IN SHARE ROW EXCLUSIVE MODE;

-- programs
CREATE TEMP TABLE import_target_programs ON COMMIT DROP AS
  SELECT r.* FROM target_import_json, jsonb_populate_recordset(NULL::curriculum.target_programs, j -> 'programs') r;
SELECT format('target-import/v1: programs: %s exported, %s inserted, %s updated', (SELECT count(*) FROM import_target_programs),
  (SELECT count(*) FROM import_target_programs i WHERE NOT EXISTS (SELECT 1 FROM curriculum.target_programs t WHERE t."Id" = i."Id")),
  (SELECT count(*) FROM import_target_programs i JOIN curriculum.target_programs t ON t."Id" = i."Id" WHERE t IS DISTINCT FROM i));
INSERT INTO curriculum.target_programs AS t SELECT * FROM import_target_programs
ON CONFLICT ("Id") DO UPDATE SET ("Source", "SourceId", "Name", "City", "District", "ScoreType", "InstitutionType", "Language", "Field", "Quota", "Placed", "MinimumScore", "MaximumScore", "Rank", "Percentile", "Scholarship", "EducationType", "CatalogYear", "ScoreYear", "PlacementStage", "SourceUrl", "UpdatedAt", "IsActive", "UniversityName", "ProgramCode", "FacultyName", "ProgramType")
  = (EXCLUDED."Source", EXCLUDED."SourceId", EXCLUDED."Name", EXCLUDED."City", EXCLUDED."District", EXCLUDED."ScoreType", EXCLUDED."InstitutionType", EXCLUDED."Language", EXCLUDED."Field", EXCLUDED."Quota", EXCLUDED."Placed", EXCLUDED."MinimumScore", EXCLUDED."MaximumScore", EXCLUDED."Rank", EXCLUDED."Percentile", EXCLUDED."Scholarship", EXCLUDED."EducationType", EXCLUDED."CatalogYear", EXCLUDED."ScoreYear", EXCLUDED."PlacementStage", EXCLUDED."SourceUrl", EXCLUDED."UpdatedAt", EXCLUDED."IsActive", EXCLUDED."UniversityName", EXCLUDED."ProgramCode", EXCLUDED."FacultyName", EXCLUDED."ProgramType")
  WHERE (t."Source", t."SourceId", t."Name", t."City", t."District", t."ScoreType", t."InstitutionType", t."Language", t."Field", t."Quota", t."Placed", t."MinimumScore", t."MaximumScore", t."Rank", t."Percentile", t."Scholarship", t."EducationType", t."CatalogYear", t."ScoreYear", t."PlacementStage", t."SourceUrl", t."UpdatedAt", t."IsActive", t."UniversityName", t."ProgramCode", t."FacultyName", t."ProgramType")
    IS DISTINCT FROM (EXCLUDED."Source", EXCLUDED."SourceId", EXCLUDED."Name", EXCLUDED."City", EXCLUDED."District", EXCLUDED."ScoreType", EXCLUDED."InstitutionType", EXCLUDED."Language", EXCLUDED."Field", EXCLUDED."Quota", EXCLUDED."Placed", EXCLUDED."MinimumScore", EXCLUDED."MaximumScore", EXCLUDED."Rank", EXCLUDED."Percentile", EXCLUDED."Scholarship", EXCLUDED."EducationType", EXCLUDED."CatalogYear", EXCLUDED."ScoreYear", EXCLUDED."PlacementStage", EXCLUDED."SourceUrl", EXCLUDED."UpdatedAt", EXCLUDED."IsActive", EXCLUDED."UniversityName", EXCLUDED."ProgramCode", EXCLUDED."FacultyName", EXCLUDED."ProgramType");

-- schools
CREATE TEMP TABLE import_target_schools ON COMMIT DROP AS
  SELECT r.* FROM target_import_json, jsonb_populate_recordset(NULL::curriculum.target_schools, j -> 'schools') r;
SELECT format('target-import/v1: schools: %s exported, %s inserted, %s updated', (SELECT count(*) FROM import_target_schools),
  (SELECT count(*) FROM import_target_schools i WHERE NOT EXISTS (SELECT 1 FROM curriculum.target_schools t WHERE t."Id" = i."Id")),
  (SELECT count(*) FROM import_target_schools i JOIN curriculum.target_schools t ON t."Id" = i."Id" WHERE t IS DISTINCT FROM i));
INSERT INTO curriculum.target_schools AS t SELECT * FROM import_target_schools
ON CONFLICT ("Id") DO UPDATE SET ("Source", "SourceId", "Name", "City", "District", "ScoreType", "InstitutionType", "Language", "Field", "Quota", "Placed", "MinimumScore", "MaximumScore", "Rank", "Percentile", "Scholarship", "EducationType", "CatalogYear", "ScoreYear", "PlacementStage", "SourceUrl", "UpdatedAt", "IsActive", "ProvinceId", "DistrictId")
  = (EXCLUDED."Source", EXCLUDED."SourceId", EXCLUDED."Name", EXCLUDED."City", EXCLUDED."District", EXCLUDED."ScoreType", EXCLUDED."InstitutionType", EXCLUDED."Language", EXCLUDED."Field", EXCLUDED."Quota", EXCLUDED."Placed", EXCLUDED."MinimumScore", EXCLUDED."MaximumScore", EXCLUDED."Rank", EXCLUDED."Percentile", EXCLUDED."Scholarship", EXCLUDED."EducationType", EXCLUDED."CatalogYear", EXCLUDED."ScoreYear", EXCLUDED."PlacementStage", EXCLUDED."SourceUrl", EXCLUDED."UpdatedAt", EXCLUDED."IsActive", EXCLUDED."ProvinceId", EXCLUDED."DistrictId")
  WHERE (t."Source", t."SourceId", t."Name", t."City", t."District", t."ScoreType", t."InstitutionType", t."Language", t."Field", t."Quota", t."Placed", t."MinimumScore", t."MaximumScore", t."Rank", t."Percentile", t."Scholarship", t."EducationType", t."CatalogYear", t."ScoreYear", t."PlacementStage", t."SourceUrl", t."UpdatedAt", t."IsActive", t."ProvinceId", t."DistrictId")
    IS DISTINCT FROM (EXCLUDED."Source", EXCLUDED."SourceId", EXCLUDED."Name", EXCLUDED."City", EXCLUDED."District", EXCLUDED."ScoreType", EXCLUDED."InstitutionType", EXCLUDED."Language", EXCLUDED."Field", EXCLUDED."Quota", EXCLUDED."Placed", EXCLUDED."MinimumScore", EXCLUDED."MaximumScore", EXCLUDED."Rank", EXCLUDED."Percentile", EXCLUDED."Scholarship", EXCLUDED."EducationType", EXCLUDED."CatalogYear", EXCLUDED."ScoreYear", EXCLUDED."PlacementStage", EXCLUDED."SourceUrl", EXCLUDED."UpdatedAt", EXCLUDED."IsActive", EXCLUDED."ProvinceId", EXCLUDED."DistrictId");

-- scoreModels
CREATE TEMP TABLE import_score_models ON COMMIT DROP AS
  SELECT r.* FROM target_import_json, jsonb_populate_recordset(NULL::curriculum.score_models, j -> 'scoreModels') r;
SELECT format('target-import/v1: scoreModels: %s exported, %s inserted, %s updated', (SELECT count(*) FROM import_score_models),
  (SELECT count(*) FROM import_score_models i WHERE NOT EXISTS (SELECT 1 FROM curriculum.score_models t WHERE t."Id" = i."Id")),
  (SELECT count(*) FROM import_score_models i JOIN curriculum.score_models t ON t."Id" = i."Id" WHERE t IS DISTINCT FROM i));
INSERT INTO curriculum.score_models AS t SELECT * FROM import_score_models
ON CONFLICT ("Id") DO UPDATE SET ("Year", "ScoreType", "BaseScore", "DiplomaWeight", "CoefficientsJson", "RanksJson", "UncertaintyShare", "UncertaintyCap", "ImportedByUserId", "ImportedAt", "CreatedAt", "UpdatedAt")
  = (EXCLUDED."Year", EXCLUDED."ScoreType", EXCLUDED."BaseScore", EXCLUDED."DiplomaWeight", EXCLUDED."CoefficientsJson", EXCLUDED."RanksJson", EXCLUDED."UncertaintyShare", EXCLUDED."UncertaintyCap", EXCLUDED."ImportedByUserId", EXCLUDED."ImportedAt", EXCLUDED."CreatedAt", EXCLUDED."UpdatedAt")
  WHERE (t."Year", t."ScoreType", t."BaseScore", t."DiplomaWeight", t."CoefficientsJson", t."RanksJson", t."UncertaintyShare", t."UncertaintyCap", t."ImportedByUserId", t."ImportedAt", t."CreatedAt", t."UpdatedAt")
    IS DISTINCT FROM (EXCLUDED."Year", EXCLUDED."ScoreType", EXCLUDED."BaseScore", EXCLUDED."DiplomaWeight", EXCLUDED."CoefficientsJson", EXCLUDED."RanksJson", EXCLUDED."UncertaintyShare", EXCLUDED."UncertaintyCap", EXCLUDED."ImportedByUserId", EXCLUDED."ImportedAt", EXCLUDED."CreatedAt", EXCLUDED."UpdatedAt");

-- scoreModelVersions
CREATE TEMP TABLE import_score_model_versions ON COMMIT DROP AS
  SELECT r.* FROM target_import_json, jsonb_populate_recordset(NULL::curriculum.score_model_versions, j -> 'scoreModelVersions') r;
SELECT format('target-import/v1: scoreModelVersions: %s exported, %s inserted, %s updated', (SELECT count(*) FROM import_score_model_versions),
  (SELECT count(*) FROM import_score_model_versions i WHERE NOT EXISTS (SELECT 1 FROM curriculum.score_model_versions t WHERE t."Id" = i."Id")),
  (SELECT count(*) FROM import_score_model_versions i JOIN curriculum.score_model_versions t ON t."Id" = i."Id" WHERE t IS DISTINCT FROM i));
INSERT INTO curriculum.score_model_versions AS t SELECT * FROM import_score_model_versions
ON CONFLICT ("Id") DO UPDATE SET ("UploadId", "Year", "ScoreType", "Action", "BaseScore", "DiplomaWeight", "CoefficientsJson", "RanksJson", "UncertaintyShare", "UncertaintyCap", "RankRows", "FileSha256", "Reason", "ActorUserId", "CreatedAt", "RestoredFromId")
  = (EXCLUDED."UploadId", EXCLUDED."Year", EXCLUDED."ScoreType", EXCLUDED."Action", EXCLUDED."BaseScore", EXCLUDED."DiplomaWeight", EXCLUDED."CoefficientsJson", EXCLUDED."RanksJson", EXCLUDED."UncertaintyShare", EXCLUDED."UncertaintyCap", EXCLUDED."RankRows", EXCLUDED."FileSha256", EXCLUDED."Reason", EXCLUDED."ActorUserId", EXCLUDED."CreatedAt", EXCLUDED."RestoredFromId")
  WHERE (t."UploadId", t."Year", t."ScoreType", t."Action", t."BaseScore", t."DiplomaWeight", t."CoefficientsJson", t."RanksJson", t."UncertaintyShare", t."UncertaintyCap", t."RankRows", t."FileSha256", t."Reason", t."ActorUserId", t."CreatedAt", t."RestoredFromId")
    IS DISTINCT FROM (EXCLUDED."UploadId", EXCLUDED."Year", EXCLUDED."ScoreType", EXCLUDED."Action", EXCLUDED."BaseScore", EXCLUDED."DiplomaWeight", EXCLUDED."CoefficientsJson", EXCLUDED."RanksJson", EXCLUDED."UncertaintyShare", EXCLUDED."UncertaintyCap", EXCLUDED."RankRows", EXCLUDED."FileSha256", EXCLUDED."Reason", EXCLUDED."ActorUserId", EXCLUDED."CreatedAt", EXCLUDED."RestoredFromId");

DO $$
BEGIN
  IF EXISTS (SELECT 1 FROM import_target_programs i WHERE NOT EXISTS (SELECT 1 FROM curriculum.target_programs t WHERE t IS NOT DISTINCT FROM i)) OR EXISTS (SELECT 1 FROM import_target_schools i WHERE NOT EXISTS (SELECT 1 FROM curriculum.target_schools t WHERE t IS NOT DISTINCT FROM i)) OR EXISTS (SELECT 1 FROM import_score_models i WHERE NOT EXISTS (SELECT 1 FROM curriculum.score_models t WHERE t IS NOT DISTINCT FROM i)) OR EXISTS (SELECT 1 FROM import_score_model_versions i WHERE NOT EXISTS (SELECT 1 FROM curriculum.score_model_versions t WHERE t IS NOT DISTINCT FROM i)) THEN
    RAISE EXCEPTION 'target-import/v1: an exported row is not in the curriculum database unchanged; nothing was kept';
  END IF;
END $$;
COMMIT;
