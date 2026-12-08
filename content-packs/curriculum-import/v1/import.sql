-- content-packs/curriculum-import/v1/import.sql (ADR-003, step 2: the first import).
-- Run on the curriculum database; the export arrives on standard input:
--   psql -X -v ON_ERROR_STOP=1 -d curriculum -f import.sql < curriculum-catalog.json
-- One transaction. Inserts the records with their Koçluk ids and updates the ones that differ; never deletes.
-- Afterwards every exported row must exist unchanged, or nothing is kept. A run that changes something records one
-- baseline change set; a second run with the same file changes nothing and records none.
\set ON_ERROR_STOP on
BEGIN;
SET LOCAL lock_timeout = '10s';
CREATE TEMP TABLE curriculum_import_doc (doc text) ON COMMIT DROP;
\copy curriculum_import_doc (doc) FROM pstdin WITH (FORMAT csv, QUOTE E'\x01', DELIMITER E'\x02')
CREATE TEMP TABLE curriculum_import_json ON COMMIT DROP AS SELECT doc::jsonb AS j FROM curriculum_import_doc WHERE doc <> '';
DO $$
BEGIN
  IF (SELECT count(*) FROM curriculum_import_json) <> 1
     OR (SELECT j ->> 'format' FROM curriculum_import_json) IS DISTINCT FROM 'curriculum-import/v1' THEN
    RAISE EXCEPTION 'curriculum-import/v1: standard input is not one curriculum-import/v1 export (run psql -f import.sql < curriculum-catalog.json)';
  END IF;
END $$;
CREATE TEMP TABLE curriculum_import_counts (position integer, name text, exported integer, inserted integer, updated integer, matching integer) ON COMMIT DROP;
LOCK TABLE curriculum.exams, curriculum.versions, curriculum.lessons, curriculum.units, curriculum.topics, curriculum.official_editions, curriculum.official_topics, curriculum.outcomes, curriculum.outcome_sources, curriculum.topic_outcomes, curriculum.yks_scopes, curriculum.edition_lesson_bindings, curriculum.exam_sessions, curriculum.outcome_duration_estimates, curriculum.topic_outcome_shares IN SHARE ROW EXCLUSIVE MODE;

-- 1. exams
WITH src AS (SELECT r.* FROM curriculum_import_json, jsonb_to_recordset(j -> 'exams') AS r("Id" uuid, "Code" varchar, "Name" varchar, "DisplayOrder" integer, "IsActive" boolean)),
up AS (
  INSERT INTO curriculum.exams AS t ("Id", "Code", "Name", "DisplayOrder", "IsActive")
  SELECT "Id", "Code", "Name", "DisplayOrder", "IsActive" FROM src
  ON CONFLICT ("Id") DO UPDATE SET "Code" = excluded."Code", "Name" = excluded."Name", "DisplayOrder" = excluded."DisplayOrder", "IsActive" = excluded."IsActive"
    WHERE (t."Code", t."Name", t."DisplayOrder", t."IsActive") IS DISTINCT FROM (excluded."Code", excluded."Name", excluded."DisplayOrder", excluded."IsActive")
  RETURNING (xmax = 0) AS inserted)
INSERT INTO curriculum_import_counts (position, name, exported, inserted, updated)
SELECT 1, 'exams', (SELECT count(*) FROM src), count(*) FILTER (WHERE inserted), count(*) FILTER (WHERE NOT inserted) FROM up;
WITH src AS (SELECT r.* FROM curriculum_import_json, jsonb_to_recordset(j -> 'exams') AS r("Id" uuid, "Code" varchar, "Name" varchar, "DisplayOrder" integer, "IsActive" boolean))
UPDATE curriculum_import_counts SET matching = (
  SELECT count(*) FROM src s JOIN curriculum.exams t ON t."Id" IS NOT DISTINCT FROM s."Id" AND t."Code" IS NOT DISTINCT FROM s."Code" AND t."Name" IS NOT DISTINCT FROM s."Name" AND t."DisplayOrder" IS NOT DISTINCT FROM s."DisplayOrder" AND t."IsActive" IS NOT DISTINCT FROM s."IsActive")
WHERE name = 'exams';

-- 2. versions
WITH src AS (SELECT r.* FROM curriculum_import_json, jsonb_to_recordset(j -> 'versions') AS r("Id" uuid, "Code" varchar, "Name" varchar, "VersionLabel" varchar, "ValidFromYear" integer, "ValidToYear" integer, "Source" varchar, "SourceUrl" varchar, "IsPublished" boolean)),
up AS (
  INSERT INTO curriculum.versions AS t ("Id", "Code", "Name", "VersionLabel", "ValidFromYear", "ValidToYear", "Source", "SourceUrl", "IsPublished")
  SELECT "Id", "Code", "Name", "VersionLabel", "ValidFromYear", "ValidToYear", "Source", "SourceUrl", "IsPublished" FROM src
  ON CONFLICT ("Id") DO UPDATE SET "Code" = excluded."Code", "Name" = excluded."Name", "VersionLabel" = excluded."VersionLabel", "ValidFromYear" = excluded."ValidFromYear", "ValidToYear" = excluded."ValidToYear", "Source" = excluded."Source", "SourceUrl" = excluded."SourceUrl", "IsPublished" = excluded."IsPublished"
    WHERE (t."Code", t."Name", t."VersionLabel", t."ValidFromYear", t."ValidToYear", t."Source", t."SourceUrl", t."IsPublished") IS DISTINCT FROM (excluded."Code", excluded."Name", excluded."VersionLabel", excluded."ValidFromYear", excluded."ValidToYear", excluded."Source", excluded."SourceUrl", excluded."IsPublished")
  RETURNING (xmax = 0) AS inserted)
INSERT INTO curriculum_import_counts (position, name, exported, inserted, updated)
SELECT 2, 'versions', (SELECT count(*) FROM src), count(*) FILTER (WHERE inserted), count(*) FILTER (WHERE NOT inserted) FROM up;
WITH src AS (SELECT r.* FROM curriculum_import_json, jsonb_to_recordset(j -> 'versions') AS r("Id" uuid, "Code" varchar, "Name" varchar, "VersionLabel" varchar, "ValidFromYear" integer, "ValidToYear" integer, "Source" varchar, "SourceUrl" varchar, "IsPublished" boolean))
UPDATE curriculum_import_counts SET matching = (
  SELECT count(*) FROM src s JOIN curriculum.versions t ON t."Id" IS NOT DISTINCT FROM s."Id" AND t."Code" IS NOT DISTINCT FROM s."Code" AND t."Name" IS NOT DISTINCT FROM s."Name" AND t."VersionLabel" IS NOT DISTINCT FROM s."VersionLabel" AND t."ValidFromYear" IS NOT DISTINCT FROM s."ValidFromYear" AND t."ValidToYear" IS NOT DISTINCT FROM s."ValidToYear" AND t."Source" IS NOT DISTINCT FROM s."Source" AND t."SourceUrl" IS NOT DISTINCT FROM s."SourceUrl" AND t."IsPublished" IS NOT DISTINCT FROM s."IsPublished")
WHERE name = 'versions';

-- 3. lessons
WITH src AS (SELECT r.* FROM curriculum_import_json, jsonb_to_recordset(j -> 'lessons') AS r("Id" uuid, "Source" varchar, "SourceId" varchar, "Name" varchar, "GradeNumber" integer, "ExamCode" varchar, "CurriculumVersionId" uuid, "IsActive" boolean)),
up AS (
  INSERT INTO curriculum.lessons AS t ("Id", "Source", "SourceId", "Name", "GradeNumber", "ExamCode", "CurriculumVersionId", "IsActive")
  SELECT "Id", "Source", "SourceId", "Name", "GradeNumber", "ExamCode", "CurriculumVersionId", "IsActive" FROM src
  ON CONFLICT ("Id") DO UPDATE SET "Source" = excluded."Source", "SourceId" = excluded."SourceId", "Name" = excluded."Name", "GradeNumber" = excluded."GradeNumber", "ExamCode" = excluded."ExamCode", "CurriculumVersionId" = excluded."CurriculumVersionId", "IsActive" = excluded."IsActive"
    WHERE (t."Source", t."SourceId", t."Name", t."GradeNumber", t."ExamCode", t."CurriculumVersionId", t."IsActive") IS DISTINCT FROM (excluded."Source", excluded."SourceId", excluded."Name", excluded."GradeNumber", excluded."ExamCode", excluded."CurriculumVersionId", excluded."IsActive")
  RETURNING (xmax = 0) AS inserted)
INSERT INTO curriculum_import_counts (position, name, exported, inserted, updated)
SELECT 3, 'lessons', (SELECT count(*) FROM src), count(*) FILTER (WHERE inserted), count(*) FILTER (WHERE NOT inserted) FROM up;
WITH src AS (SELECT r.* FROM curriculum_import_json, jsonb_to_recordset(j -> 'lessons') AS r("Id" uuid, "Source" varchar, "SourceId" varchar, "Name" varchar, "GradeNumber" integer, "ExamCode" varchar, "CurriculumVersionId" uuid, "IsActive" boolean))
UPDATE curriculum_import_counts SET matching = (
  SELECT count(*) FROM src s JOIN curriculum.lessons t ON t."Id" IS NOT DISTINCT FROM s."Id" AND t."Source" IS NOT DISTINCT FROM s."Source" AND t."SourceId" IS NOT DISTINCT FROM s."SourceId" AND t."Name" IS NOT DISTINCT FROM s."Name" AND t."GradeNumber" IS NOT DISTINCT FROM s."GradeNumber" AND t."ExamCode" IS NOT DISTINCT FROM s."ExamCode" AND t."CurriculumVersionId" IS NOT DISTINCT FROM s."CurriculumVersionId" AND t."IsActive" IS NOT DISTINCT FROM s."IsActive")
WHERE name = 'lessons';

-- 4. units
WITH src AS (SELECT r.* FROM curriculum_import_json, jsonb_to_recordset(j -> 'units') AS r("Id" uuid, "Source" varchar, "SourceId" varchar, "LessonId" uuid, "Name" varchar, "DisplayOrder" integer, "IsActive" boolean)),
up AS (
  INSERT INTO curriculum.units AS t ("Id", "Source", "SourceId", "LessonId", "Name", "DisplayOrder", "IsActive")
  SELECT "Id", "Source", "SourceId", "LessonId", "Name", "DisplayOrder", "IsActive" FROM src
  ON CONFLICT ("Id") DO UPDATE SET "Source" = excluded."Source", "SourceId" = excluded."SourceId", "LessonId" = excluded."LessonId", "Name" = excluded."Name", "DisplayOrder" = excluded."DisplayOrder", "IsActive" = excluded."IsActive"
    WHERE (t."Source", t."SourceId", t."LessonId", t."Name", t."DisplayOrder", t."IsActive") IS DISTINCT FROM (excluded."Source", excluded."SourceId", excluded."LessonId", excluded."Name", excluded."DisplayOrder", excluded."IsActive")
  RETURNING (xmax = 0) AS inserted)
INSERT INTO curriculum_import_counts (position, name, exported, inserted, updated)
SELECT 4, 'units', (SELECT count(*) FROM src), count(*) FILTER (WHERE inserted), count(*) FILTER (WHERE NOT inserted) FROM up;
WITH src AS (SELECT r.* FROM curriculum_import_json, jsonb_to_recordset(j -> 'units') AS r("Id" uuid, "Source" varchar, "SourceId" varchar, "LessonId" uuid, "Name" varchar, "DisplayOrder" integer, "IsActive" boolean))
UPDATE curriculum_import_counts SET matching = (
  SELECT count(*) FROM src s JOIN curriculum.units t ON t."Id" IS NOT DISTINCT FROM s."Id" AND t."Source" IS NOT DISTINCT FROM s."Source" AND t."SourceId" IS NOT DISTINCT FROM s."SourceId" AND t."LessonId" IS NOT DISTINCT FROM s."LessonId" AND t."Name" IS NOT DISTINCT FROM s."Name" AND t."DisplayOrder" IS NOT DISTINCT FROM s."DisplayOrder" AND t."IsActive" IS NOT DISTINCT FROM s."IsActive")
WHERE name = 'units';

-- 5. topics
WITH src AS (SELECT r.* FROM curriculum_import_json, jsonb_to_recordset(j -> 'topics') AS r("Id" uuid, "Source" varchar, "SourceId" varchar, "LessonId" uuid, "UnitId" uuid, "ParentId" uuid, "Name" varchar, "DisplayOrder" integer, "IsActive" boolean, "EstimatedMinutes" integer, "YieldWeight" integer)),
up AS (
  INSERT INTO curriculum.topics AS t ("Id", "Source", "SourceId", "LessonId", "UnitId", "ParentId", "Name", "DisplayOrder", "IsActive", "EstimatedMinutes", "YieldWeight")
  SELECT "Id", "Source", "SourceId", "LessonId", "UnitId", "ParentId", "Name", "DisplayOrder", "IsActive", "EstimatedMinutes", "YieldWeight" FROM src
  ON CONFLICT ("Id") DO UPDATE SET "Source" = excluded."Source", "SourceId" = excluded."SourceId", "LessonId" = excluded."LessonId", "UnitId" = excluded."UnitId", "ParentId" = excluded."ParentId", "Name" = excluded."Name", "DisplayOrder" = excluded."DisplayOrder", "IsActive" = excluded."IsActive", "EstimatedMinutes" = excluded."EstimatedMinutes", "YieldWeight" = excluded."YieldWeight"
    WHERE (t."Source", t."SourceId", t."LessonId", t."UnitId", t."ParentId", t."Name", t."DisplayOrder", t."IsActive", t."EstimatedMinutes", t."YieldWeight") IS DISTINCT FROM (excluded."Source", excluded."SourceId", excluded."LessonId", excluded."UnitId", excluded."ParentId", excluded."Name", excluded."DisplayOrder", excluded."IsActive", excluded."EstimatedMinutes", excluded."YieldWeight")
  RETURNING (xmax = 0) AS inserted)
INSERT INTO curriculum_import_counts (position, name, exported, inserted, updated)
SELECT 5, 'topics', (SELECT count(*) FROM src), count(*) FILTER (WHERE inserted), count(*) FILTER (WHERE NOT inserted) FROM up;
WITH src AS (SELECT r.* FROM curriculum_import_json, jsonb_to_recordset(j -> 'topics') AS r("Id" uuid, "Source" varchar, "SourceId" varchar, "LessonId" uuid, "UnitId" uuid, "ParentId" uuid, "Name" varchar, "DisplayOrder" integer, "IsActive" boolean, "EstimatedMinutes" integer, "YieldWeight" integer))
UPDATE curriculum_import_counts SET matching = (
  SELECT count(*) FROM src s JOIN curriculum.topics t ON t."Id" IS NOT DISTINCT FROM s."Id" AND t."Source" IS NOT DISTINCT FROM s."Source" AND t."SourceId" IS NOT DISTINCT FROM s."SourceId" AND t."LessonId" IS NOT DISTINCT FROM s."LessonId" AND t."UnitId" IS NOT DISTINCT FROM s."UnitId" AND t."ParentId" IS NOT DISTINCT FROM s."ParentId" AND t."Name" IS NOT DISTINCT FROM s."Name" AND t."DisplayOrder" IS NOT DISTINCT FROM s."DisplayOrder" AND t."IsActive" IS NOT DISTINCT FROM s."IsActive" AND t."EstimatedMinutes" IS NOT DISTINCT FROM s."EstimatedMinutes" AND t."YieldWeight" IS NOT DISTINCT FROM s."YieldWeight")
WHERE name = 'topics';

-- 6. official_editions
WITH src AS (SELECT r.* FROM curriculum_import_json, jsonb_to_recordset(j -> 'officialEditions') AS r("Id" uuid, "Code" varchar, "ExamCode" varchar, "GradeNumber" integer, "SubjectName" varchar, "AcademicYearStart" integer, "AcademicYearEnd" integer, "SourceUrl" varchar, "DocumentSha256" varchar, "ScopeEvidenceUrl" varchar, "PackageSha256" varchar)),
up AS (
  INSERT INTO curriculum.official_editions AS t ("Id", "Code", "ExamCode", "GradeNumber", "SubjectName", "AcademicYearStart", "AcademicYearEnd", "SourceUrl", "DocumentSha256", "ScopeEvidenceUrl", "PackageSha256")
  SELECT "Id", "Code", "ExamCode", "GradeNumber", "SubjectName", "AcademicYearStart", "AcademicYearEnd", "SourceUrl", "DocumentSha256", "ScopeEvidenceUrl", "PackageSha256" FROM src
  ON CONFLICT ("Id") DO UPDATE SET "Code" = excluded."Code", "ExamCode" = excluded."ExamCode", "GradeNumber" = excluded."GradeNumber", "SubjectName" = excluded."SubjectName", "AcademicYearStart" = excluded."AcademicYearStart", "AcademicYearEnd" = excluded."AcademicYearEnd", "SourceUrl" = excluded."SourceUrl", "DocumentSha256" = excluded."DocumentSha256", "ScopeEvidenceUrl" = excluded."ScopeEvidenceUrl", "PackageSha256" = excluded."PackageSha256"
    WHERE (t."Code", t."ExamCode", t."GradeNumber", t."SubjectName", t."AcademicYearStart", t."AcademicYearEnd", t."SourceUrl", t."DocumentSha256", t."ScopeEvidenceUrl", t."PackageSha256") IS DISTINCT FROM (excluded."Code", excluded."ExamCode", excluded."GradeNumber", excluded."SubjectName", excluded."AcademicYearStart", excluded."AcademicYearEnd", excluded."SourceUrl", excluded."DocumentSha256", excluded."ScopeEvidenceUrl", excluded."PackageSha256")
  RETURNING (xmax = 0) AS inserted)
INSERT INTO curriculum_import_counts (position, name, exported, inserted, updated)
SELECT 6, 'official_editions', (SELECT count(*) FROM src), count(*) FILTER (WHERE inserted), count(*) FILTER (WHERE NOT inserted) FROM up;
WITH src AS (SELECT r.* FROM curriculum_import_json, jsonb_to_recordset(j -> 'officialEditions') AS r("Id" uuid, "Code" varchar, "ExamCode" varchar, "GradeNumber" integer, "SubjectName" varchar, "AcademicYearStart" integer, "AcademicYearEnd" integer, "SourceUrl" varchar, "DocumentSha256" varchar, "ScopeEvidenceUrl" varchar, "PackageSha256" varchar))
UPDATE curriculum_import_counts SET matching = (
  SELECT count(*) FROM src s JOIN curriculum.official_editions t ON t."Id" IS NOT DISTINCT FROM s."Id" AND t."Code" IS NOT DISTINCT FROM s."Code" AND t."ExamCode" IS NOT DISTINCT FROM s."ExamCode" AND t."GradeNumber" IS NOT DISTINCT FROM s."GradeNumber" AND t."SubjectName" IS NOT DISTINCT FROM s."SubjectName" AND t."AcademicYearStart" IS NOT DISTINCT FROM s."AcademicYearStart" AND t."AcademicYearEnd" IS NOT DISTINCT FROM s."AcademicYearEnd" AND t."SourceUrl" IS NOT DISTINCT FROM s."SourceUrl" AND t."DocumentSha256" IS NOT DISTINCT FROM s."DocumentSha256" AND t."ScopeEvidenceUrl" IS NOT DISTINCT FROM s."ScopeEvidenceUrl" AND t."PackageSha256" IS NOT DISTINCT FROM s."PackageSha256")
WHERE name = 'official_editions';

-- 7. official_topics
WITH src AS (SELECT r.* FROM curriculum_import_json, jsonb_to_recordset(j -> 'officialTopics') AS r("Id" uuid, "EditionId" uuid, "Code" varchar, "Name" varchar, "OutcomeCount" integer, "LessonPeriods" integer)),
up AS (
  INSERT INTO curriculum.official_topics AS t ("Id", "EditionId", "Code", "Name", "OutcomeCount", "LessonPeriods")
  SELECT "Id", "EditionId", "Code", "Name", "OutcomeCount", "LessonPeriods" FROM src
  ON CONFLICT ("Id") DO UPDATE SET "EditionId" = excluded."EditionId", "Code" = excluded."Code", "Name" = excluded."Name", "OutcomeCount" = excluded."OutcomeCount", "LessonPeriods" = excluded."LessonPeriods"
    WHERE (t."EditionId", t."Code", t."Name", t."OutcomeCount", t."LessonPeriods") IS DISTINCT FROM (excluded."EditionId", excluded."Code", excluded."Name", excluded."OutcomeCount", excluded."LessonPeriods")
  RETURNING (xmax = 0) AS inserted)
INSERT INTO curriculum_import_counts (position, name, exported, inserted, updated)
SELECT 7, 'official_topics', (SELECT count(*) FROM src), count(*) FILTER (WHERE inserted), count(*) FILTER (WHERE NOT inserted) FROM up;
WITH src AS (SELECT r.* FROM curriculum_import_json, jsonb_to_recordset(j -> 'officialTopics') AS r("Id" uuid, "EditionId" uuid, "Code" varchar, "Name" varchar, "OutcomeCount" integer, "LessonPeriods" integer))
UPDATE curriculum_import_counts SET matching = (
  SELECT count(*) FROM src s JOIN curriculum.official_topics t ON t."Id" IS NOT DISTINCT FROM s."Id" AND t."EditionId" IS NOT DISTINCT FROM s."EditionId" AND t."Code" IS NOT DISTINCT FROM s."Code" AND t."Name" IS NOT DISTINCT FROM s."Name" AND t."OutcomeCount" IS NOT DISTINCT FROM s."OutcomeCount" AND t."LessonPeriods" IS NOT DISTINCT FROM s."LessonPeriods")
WHERE name = 'official_topics';

-- 8. outcomes
WITH src AS (SELECT r.* FROM curriculum_import_json, jsonb_to_recordset(j -> 'outcomes') AS r("Id" uuid, "EditionId" uuid, "OfficialTopicId" uuid, "ParentOutcomeId" uuid, "Code" varchar, "Name" varchar, "Notes" varchar, "SourcePage" integer, "SourceKind" varchar, "SourceUrl" varchar, "DisplayOrder" integer, "IsArchived" boolean)),
up AS (
  INSERT INTO curriculum.outcomes AS t ("Id", "EditionId", "OfficialTopicId", "ParentOutcomeId", "Code", "Name", "Notes", "SourcePage", "SourceKind", "SourceUrl", "DisplayOrder", "IsArchived")
  SELECT "Id", "EditionId", "OfficialTopicId", "ParentOutcomeId", "Code", "Name", "Notes", "SourcePage", "SourceKind", "SourceUrl", "DisplayOrder", "IsArchived" FROM src
  ON CONFLICT ("Id") DO UPDATE SET "EditionId" = excluded."EditionId", "OfficialTopicId" = excluded."OfficialTopicId", "ParentOutcomeId" = excluded."ParentOutcomeId", "Code" = excluded."Code", "Name" = excluded."Name", "Notes" = excluded."Notes", "SourcePage" = excluded."SourcePage", "SourceKind" = excluded."SourceKind", "SourceUrl" = excluded."SourceUrl", "DisplayOrder" = excluded."DisplayOrder", "IsArchived" = excluded."IsArchived"
    WHERE (t."EditionId", t."OfficialTopicId", t."ParentOutcomeId", t."Code", t."Name", t."Notes", t."SourcePage", t."SourceKind", t."SourceUrl", t."DisplayOrder", t."IsArchived") IS DISTINCT FROM (excluded."EditionId", excluded."OfficialTopicId", excluded."ParentOutcomeId", excluded."Code", excluded."Name", excluded."Notes", excluded."SourcePage", excluded."SourceKind", excluded."SourceUrl", excluded."DisplayOrder", excluded."IsArchived")
  RETURNING (xmax = 0) AS inserted)
INSERT INTO curriculum_import_counts (position, name, exported, inserted, updated)
SELECT 8, 'outcomes', (SELECT count(*) FROM src), count(*) FILTER (WHERE inserted), count(*) FILTER (WHERE NOT inserted) FROM up;
WITH src AS (SELECT r.* FROM curriculum_import_json, jsonb_to_recordset(j -> 'outcomes') AS r("Id" uuid, "EditionId" uuid, "OfficialTopicId" uuid, "ParentOutcomeId" uuid, "Code" varchar, "Name" varchar, "Notes" varchar, "SourcePage" integer, "SourceKind" varchar, "SourceUrl" varchar, "DisplayOrder" integer, "IsArchived" boolean))
UPDATE curriculum_import_counts SET matching = (
  SELECT count(*) FROM src s JOIN curriculum.outcomes t ON t."Id" IS NOT DISTINCT FROM s."Id" AND t."EditionId" IS NOT DISTINCT FROM s."EditionId" AND t."OfficialTopicId" IS NOT DISTINCT FROM s."OfficialTopicId" AND t."ParentOutcomeId" IS NOT DISTINCT FROM s."ParentOutcomeId" AND t."Code" IS NOT DISTINCT FROM s."Code" AND t."Name" IS NOT DISTINCT FROM s."Name" AND t."Notes" IS NOT DISTINCT FROM s."Notes" AND t."SourcePage" IS NOT DISTINCT FROM s."SourcePage" AND t."SourceKind" IS NOT DISTINCT FROM s."SourceKind" AND t."SourceUrl" IS NOT DISTINCT FROM s."SourceUrl" AND t."DisplayOrder" IS NOT DISTINCT FROM s."DisplayOrder" AND t."IsArchived" IS NOT DISTINCT FROM s."IsArchived")
WHERE name = 'outcomes';

-- 9. outcome_sources
WITH src AS (SELECT r.* FROM curriculum_import_json, jsonb_to_recordset(j -> 'outcomeSources') AS r("Id" uuid, "OutcomeId" uuid, "Source" varchar, "SourceId" varchar)),
up AS (
  INSERT INTO curriculum.outcome_sources AS t ("Id", "OutcomeId", "Source", "SourceId")
  SELECT "Id", "OutcomeId", "Source", "SourceId" FROM src
  ON CONFLICT ("Id") DO UPDATE SET "OutcomeId" = excluded."OutcomeId", "Source" = excluded."Source", "SourceId" = excluded."SourceId"
    WHERE (t."OutcomeId", t."Source", t."SourceId") IS DISTINCT FROM (excluded."OutcomeId", excluded."Source", excluded."SourceId")
  RETURNING (xmax = 0) AS inserted)
INSERT INTO curriculum_import_counts (position, name, exported, inserted, updated)
SELECT 9, 'outcome_sources', (SELECT count(*) FROM src), count(*) FILTER (WHERE inserted), count(*) FILTER (WHERE NOT inserted) FROM up;
WITH src AS (SELECT r.* FROM curriculum_import_json, jsonb_to_recordset(j -> 'outcomeSources') AS r("Id" uuid, "OutcomeId" uuid, "Source" varchar, "SourceId" varchar))
UPDATE curriculum_import_counts SET matching = (
  SELECT count(*) FROM src s JOIN curriculum.outcome_sources t ON t."Id" IS NOT DISTINCT FROM s."Id" AND t."OutcomeId" IS NOT DISTINCT FROM s."OutcomeId" AND t."Source" IS NOT DISTINCT FROM s."Source" AND t."SourceId" IS NOT DISTINCT FROM s."SourceId")
WHERE name = 'outcome_sources';

-- 10. topic_outcomes
WITH src AS (SELECT r.* FROM curriculum_import_json, jsonb_to_recordset(j -> 'topicOutcomes') AS r("TopicId" uuid, "OutcomeId" uuid, "IsApproved" boolean, "IsRejected" boolean, "Evidence" varchar, "ReviewedBy" uuid, "ReviewedAt" timestamptz)),
up AS (
  INSERT INTO curriculum.topic_outcomes AS t ("TopicId", "OutcomeId", "IsApproved", "IsRejected", "Evidence", "ReviewedBy", "ReviewedAt")
  SELECT "TopicId", "OutcomeId", "IsApproved", "IsRejected", "Evidence", "ReviewedBy", "ReviewedAt" FROM src
  ON CONFLICT ("TopicId", "OutcomeId") DO UPDATE SET "IsApproved" = excluded."IsApproved", "IsRejected" = excluded."IsRejected", "Evidence" = excluded."Evidence", "ReviewedBy" = excluded."ReviewedBy", "ReviewedAt" = excluded."ReviewedAt"
    WHERE (t."IsApproved", t."IsRejected", t."Evidence", t."ReviewedBy", t."ReviewedAt") IS DISTINCT FROM (excluded."IsApproved", excluded."IsRejected", excluded."Evidence", excluded."ReviewedBy", excluded."ReviewedAt")
  RETURNING (xmax = 0) AS inserted)
INSERT INTO curriculum_import_counts (position, name, exported, inserted, updated)
SELECT 10, 'topic_outcomes', (SELECT count(*) FROM src), count(*) FILTER (WHERE inserted), count(*) FILTER (WHERE NOT inserted) FROM up;
WITH src AS (SELECT r.* FROM curriculum_import_json, jsonb_to_recordset(j -> 'topicOutcomes') AS r("TopicId" uuid, "OutcomeId" uuid, "IsApproved" boolean, "IsRejected" boolean, "Evidence" varchar, "ReviewedBy" uuid, "ReviewedAt" timestamptz))
UPDATE curriculum_import_counts SET matching = (
  SELECT count(*) FROM src s JOIN curriculum.topic_outcomes t ON t."TopicId" IS NOT DISTINCT FROM s."TopicId" AND t."OutcomeId" IS NOT DISTINCT FROM s."OutcomeId" AND t."IsApproved" IS NOT DISTINCT FROM s."IsApproved" AND t."IsRejected" IS NOT DISTINCT FROM s."IsRejected" AND t."Evidence" IS NOT DISTINCT FROM s."Evidence" AND t."ReviewedBy" IS NOT DISTINCT FROM s."ReviewedBy" AND t."ReviewedAt" IS NOT DISTINCT FROM s."ReviewedAt")
WHERE name = 'topic_outcomes';

-- 11. yks_scopes
WITH src AS (SELECT r.* FROM curriculum_import_json, jsonb_to_recordset(j -> 'yksScopes') AS r("TopicId" uuid, "ScoreType" varchar, "TestCode" varchar, "ExamCode" varchar, "ForeignLanguage" varchar, "Evidence" varchar, "ExcludedOutcomeIds" uuid[])),
up AS (
  INSERT INTO curriculum.yks_scopes AS t ("TopicId", "ScoreType", "TestCode", "ExamCode", "ForeignLanguage", "Evidence", "ExcludedOutcomeIds")
  SELECT "TopicId", "ScoreType", "TestCode", "ExamCode", "ForeignLanguage", "Evidence", "ExcludedOutcomeIds" FROM src
  ON CONFLICT ("TopicId", "ScoreType", "TestCode") DO UPDATE SET "ExamCode" = excluded."ExamCode", "ForeignLanguage" = excluded."ForeignLanguage", "Evidence" = excluded."Evidence", "ExcludedOutcomeIds" = excluded."ExcludedOutcomeIds"
    WHERE (t."ExamCode", t."ForeignLanguage", t."Evidence", t."ExcludedOutcomeIds") IS DISTINCT FROM (excluded."ExamCode", excluded."ForeignLanguage", excluded."Evidence", excluded."ExcludedOutcomeIds")
  RETURNING (xmax = 0) AS inserted)
INSERT INTO curriculum_import_counts (position, name, exported, inserted, updated)
SELECT 11, 'yks_scopes', (SELECT count(*) FROM src), count(*) FILTER (WHERE inserted), count(*) FILTER (WHERE NOT inserted) FROM up;
WITH src AS (SELECT r.* FROM curriculum_import_json, jsonb_to_recordset(j -> 'yksScopes') AS r("TopicId" uuid, "ScoreType" varchar, "TestCode" varchar, "ExamCode" varchar, "ForeignLanguage" varchar, "Evidence" varchar, "ExcludedOutcomeIds" uuid[]))
UPDATE curriculum_import_counts SET matching = (
  SELECT count(*) FROM src s JOIN curriculum.yks_scopes t ON t."TopicId" IS NOT DISTINCT FROM s."TopicId" AND t."ScoreType" IS NOT DISTINCT FROM s."ScoreType" AND t."TestCode" IS NOT DISTINCT FROM s."TestCode" AND t."ExamCode" IS NOT DISTINCT FROM s."ExamCode" AND t."ForeignLanguage" IS NOT DISTINCT FROM s."ForeignLanguage" AND t."Evidence" IS NOT DISTINCT FROM s."Evidence" AND t."ExcludedOutcomeIds" IS NOT DISTINCT FROM s."ExcludedOutcomeIds")
WHERE name = 'yks_scopes';

-- 12. edition_lesson_bindings
WITH src AS (SELECT r.* FROM curriculum_import_json, jsonb_to_recordset(j -> 'editionLessonBindings') AS r("EditionId" uuid, "LessonId" uuid)),
up AS (
  INSERT INTO curriculum.edition_lesson_bindings AS t ("EditionId", "LessonId")
  SELECT "EditionId", "LessonId" FROM src
  ON CONFLICT ("EditionId", "LessonId") DO NOTHING
  RETURNING (xmax = 0) AS inserted)
INSERT INTO curriculum_import_counts (position, name, exported, inserted, updated)
SELECT 12, 'edition_lesson_bindings', (SELECT count(*) FROM src), count(*) FILTER (WHERE inserted), count(*) FILTER (WHERE NOT inserted) FROM up;
WITH src AS (SELECT r.* FROM curriculum_import_json, jsonb_to_recordset(j -> 'editionLessonBindings') AS r("EditionId" uuid, "LessonId" uuid))
UPDATE curriculum_import_counts SET matching = (
  SELECT count(*) FROM src s JOIN curriculum.edition_lesson_bindings t ON t."EditionId" IS NOT DISTINCT FROM s."EditionId" AND t."LessonId" IS NOT DISTINCT FROM s."LessonId")
WHERE name = 'edition_lesson_bindings';

-- 13. exam_sessions
WITH src AS (SELECT r.* FROM curriculum_import_json, jsonb_to_recordset(j -> 'examSessions') AS r("Id" uuid, "ExamId" uuid, "Date" date, "Label" varchar, "ApplicationStart" date, "ApplicationEnd" date)),
up AS (
  INSERT INTO curriculum.exam_sessions AS t ("Id", "ExamId", "Date", "Label", "ApplicationStart", "ApplicationEnd")
  SELECT "Id", "ExamId", "Date", "Label", "ApplicationStart", "ApplicationEnd" FROM src
  ON CONFLICT ("Id") DO UPDATE SET "ExamId" = excluded."ExamId", "Date" = excluded."Date", "Label" = excluded."Label", "ApplicationStart" = excluded."ApplicationStart", "ApplicationEnd" = excluded."ApplicationEnd"
    WHERE (t."ExamId", t."Date", t."Label", t."ApplicationStart", t."ApplicationEnd") IS DISTINCT FROM (excluded."ExamId", excluded."Date", excluded."Label", excluded."ApplicationStart", excluded."ApplicationEnd")
  RETURNING (xmax = 0) AS inserted)
INSERT INTO curriculum_import_counts (position, name, exported, inserted, updated)
SELECT 13, 'exam_sessions', (SELECT count(*) FROM src), count(*) FILTER (WHERE inserted), count(*) FILTER (WHERE NOT inserted) FROM up;
WITH src AS (SELECT r.* FROM curriculum_import_json, jsonb_to_recordset(j -> 'examSessions') AS r("Id" uuid, "ExamId" uuid, "Date" date, "Label" varchar, "ApplicationStart" date, "ApplicationEnd" date))
UPDATE curriculum_import_counts SET matching = (
  SELECT count(*) FROM src s JOIN curriculum.exam_sessions t ON t."Id" IS NOT DISTINCT FROM s."Id" AND t."ExamId" IS NOT DISTINCT FROM s."ExamId" AND t."Date" IS NOT DISTINCT FROM s."Date" AND t."Label" IS NOT DISTINCT FROM s."Label" AND t."ApplicationStart" IS NOT DISTINCT FROM s."ApplicationStart" AND t."ApplicationEnd" IS NOT DISTINCT FROM s."ApplicationEnd")
WHERE name = 'exam_sessions';

-- 14. outcome_duration_estimates
WITH src AS (SELECT r.* FROM curriculum_import_json, jsonb_to_recordset(j -> 'durationEstimates') AS r("Id" uuid, "OutcomeId" uuid, "Number" integer, "LearningMinutes" integer, "PracticeMinutes" integer, "CheckMinutes" integer, "Method" varchar, "Confidence" varchar, "Evidence" varchar, "ReviewedBy" uuid, "ReviewedAt" timestamptz, "IsPublished" boolean)),
up AS (
  INSERT INTO curriculum.outcome_duration_estimates AS t ("Id", "OutcomeId", "Number", "LearningMinutes", "PracticeMinutes", "CheckMinutes", "Method", "Confidence", "Evidence", "ReviewedBy", "ReviewedAt", "IsPublished")
  SELECT "Id", "OutcomeId", "Number", "LearningMinutes", "PracticeMinutes", "CheckMinutes", "Method", "Confidence", "Evidence", "ReviewedBy", "ReviewedAt", "IsPublished" FROM src
  ON CONFLICT ("Id") DO UPDATE SET "OutcomeId" = excluded."OutcomeId", "Number" = excluded."Number", "LearningMinutes" = excluded."LearningMinutes", "PracticeMinutes" = excluded."PracticeMinutes", "CheckMinutes" = excluded."CheckMinutes", "Method" = excluded."Method", "Confidence" = excluded."Confidence", "Evidence" = excluded."Evidence", "ReviewedBy" = excluded."ReviewedBy", "ReviewedAt" = excluded."ReviewedAt", "IsPublished" = excluded."IsPublished"
    WHERE (t."OutcomeId", t."Number", t."LearningMinutes", t."PracticeMinutes", t."CheckMinutes", t."Method", t."Confidence", t."Evidence", t."ReviewedBy", t."ReviewedAt", t."IsPublished") IS DISTINCT FROM (excluded."OutcomeId", excluded."Number", excluded."LearningMinutes", excluded."PracticeMinutes", excluded."CheckMinutes", excluded."Method", excluded."Confidence", excluded."Evidence", excluded."ReviewedBy", excluded."ReviewedAt", excluded."IsPublished")
  RETURNING (xmax = 0) AS inserted)
INSERT INTO curriculum_import_counts (position, name, exported, inserted, updated)
SELECT 14, 'outcome_duration_estimates', (SELECT count(*) FROM src), count(*) FILTER (WHERE inserted), count(*) FILTER (WHERE NOT inserted) FROM up;
WITH src AS (SELECT r.* FROM curriculum_import_json, jsonb_to_recordset(j -> 'durationEstimates') AS r("Id" uuid, "OutcomeId" uuid, "Number" integer, "LearningMinutes" integer, "PracticeMinutes" integer, "CheckMinutes" integer, "Method" varchar, "Confidence" varchar, "Evidence" varchar, "ReviewedBy" uuid, "ReviewedAt" timestamptz, "IsPublished" boolean))
UPDATE curriculum_import_counts SET matching = (
  SELECT count(*) FROM src s JOIN curriculum.outcome_duration_estimates t ON t."Id" IS NOT DISTINCT FROM s."Id" AND t."OutcomeId" IS NOT DISTINCT FROM s."OutcomeId" AND t."Number" IS NOT DISTINCT FROM s."Number" AND t."LearningMinutes" IS NOT DISTINCT FROM s."LearningMinutes" AND t."PracticeMinutes" IS NOT DISTINCT FROM s."PracticeMinutes" AND t."CheckMinutes" IS NOT DISTINCT FROM s."CheckMinutes" AND t."Method" IS NOT DISTINCT FROM s."Method" AND t."Confidence" IS NOT DISTINCT FROM s."Confidence" AND t."Evidence" IS NOT DISTINCT FROM s."Evidence" AND t."ReviewedBy" IS NOT DISTINCT FROM s."ReviewedBy" AND t."ReviewedAt" IS NOT DISTINCT FROM s."ReviewedAt" AND t."IsPublished" IS NOT DISTINCT FROM s."IsPublished")
WHERE name = 'outcome_duration_estimates';

-- 15. topic_outcome_shares
WITH src AS (SELECT r.* FROM curriculum_import_json, jsonb_to_recordset(j -> 'topicOutcomeShares') AS r("TopicId" uuid, "OutcomeId" uuid, "EstimateId" uuid, "LearningMinutes" integer, "PracticeMinutes" integer, "CheckMinutes" integer, "ScopeDescription" varchar)),
up AS (
  INSERT INTO curriculum.topic_outcome_shares AS t ("TopicId", "OutcomeId", "EstimateId", "LearningMinutes", "PracticeMinutes", "CheckMinutes", "ScopeDescription")
  SELECT "TopicId", "OutcomeId", "EstimateId", "LearningMinutes", "PracticeMinutes", "CheckMinutes", "ScopeDescription" FROM src
  ON CONFLICT ("TopicId", "OutcomeId", "EstimateId") DO UPDATE SET "LearningMinutes" = excluded."LearningMinutes", "PracticeMinutes" = excluded."PracticeMinutes", "CheckMinutes" = excluded."CheckMinutes", "ScopeDescription" = excluded."ScopeDescription"
    WHERE (t."LearningMinutes", t."PracticeMinutes", t."CheckMinutes", t."ScopeDescription") IS DISTINCT FROM (excluded."LearningMinutes", excluded."PracticeMinutes", excluded."CheckMinutes", excluded."ScopeDescription")
  RETURNING (xmax = 0) AS inserted)
INSERT INTO curriculum_import_counts (position, name, exported, inserted, updated)
SELECT 15, 'topic_outcome_shares', (SELECT count(*) FROM src), count(*) FILTER (WHERE inserted), count(*) FILTER (WHERE NOT inserted) FROM up;
WITH src AS (SELECT r.* FROM curriculum_import_json, jsonb_to_recordset(j -> 'topicOutcomeShares') AS r("TopicId" uuid, "OutcomeId" uuid, "EstimateId" uuid, "LearningMinutes" integer, "PracticeMinutes" integer, "CheckMinutes" integer, "ScopeDescription" varchar))
UPDATE curriculum_import_counts SET matching = (
  SELECT count(*) FROM src s JOIN curriculum.topic_outcome_shares t ON t."TopicId" IS NOT DISTINCT FROM s."TopicId" AND t."OutcomeId" IS NOT DISTINCT FROM s."OutcomeId" AND t."EstimateId" IS NOT DISTINCT FROM s."EstimateId" AND t."LearningMinutes" IS NOT DISTINCT FROM s."LearningMinutes" AND t."PracticeMinutes" IS NOT DISTINCT FROM s."PracticeMinutes" AND t."CheckMinutes" IS NOT DISTINCT FROM s."CheckMinutes" AND t."ScopeDescription" IS NOT DISTINCT FROM s."ScopeDescription")
WHERE name = 'topic_outcome_shares';

DO $$
DECLARE row record; total_inserted integer; total_updated integer; change_set bigint;
BEGIN
  FOR row IN SELECT * FROM curriculum_import_counts ORDER BY position LOOP
    RAISE NOTICE '%: % exported, % inserted, % updated, % matching', row.name, row.exported, row.inserted, row.updated, row.matching;
    IF row.matching <> row.exported THEN
      RAISE EXCEPTION 'curriculum-import/v1: %: % of % exported rows match after the import; nothing was kept', row.name, row.matching, row.exported;
    END IF;
  END LOOP;
  SELECT sum(inserted), sum(updated) INTO total_inserted, total_updated FROM curriculum_import_counts;
  IF total_inserted + total_updated > 0 THEN
    INSERT INTO curriculum.change_sets ("PublishedAt", "PublishedBy", "Summary", "Payload")
    VALUES (now(), NULL, 'Koçluk kataloğunun aktarımı (curriculum-import/v1)',
      jsonb_build_object('kind', 'baseline', 'format', 'curriculum-import/v1', 'tables',
        (SELECT jsonb_object_agg(name, jsonb_build_object('exported', exported, 'inserted', inserted, 'updated', updated)) FROM curriculum_import_counts)))
    RETURNING "Sequence" INTO change_set;
    RAISE NOTICE 'curriculum-import/v1: % inserted, % updated; change set %', total_inserted, total_updated, change_set;
  ELSE
    RAISE NOTICE 'curriculum-import/v1: 0 inserted, 0 updated; nothing changed';
  END IF;
END $$;
COMMIT;
