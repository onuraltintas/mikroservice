-- content-packs/curriculum-import/v1/export.sql (ADR-003, step 2: the first import).
-- Run on the Koçluk database, read-only. Prints the curriculum-owned part of the Koçluk catalog as ONE line of JSON,
-- with every record's Koçluk id, including the study data that describes the curriculum (topic minutes and yield
-- weight, exam sessions, duration estimates and topic shares; decision 07.12.2026). Student data is not exported.
--   PGOPTIONS='-c default_transaction_read_only=on' psql -X -qAt -v ON_ERROR_STOP=1 -d coaching_db -f export.sql > curriculum-catalog.json
\set ON_ERROR_STOP on
BEGIN TRANSACTION ISOLATION LEVEL REPEATABLE READ READ ONLY;
SELECT jsonb_build_object(
  'format', 'curriculum-import/v1',
  'exams', (SELECT coalesce(jsonb_agg(to_jsonb(x) ORDER BY x."Id"), '[]'::jsonb)
    FROM (SELECT "Id", "Code", "Name", "DisplayOrder", "IsActive" FROM coaching.study_catalog_exams) x),
  'versions', (SELECT coalesce(jsonb_agg(to_jsonb(x) ORDER BY x."Id"), '[]'::jsonb)
    FROM (SELECT "Id", "Code", "Name", "VersionLabel", "ValidFromYear", "ValidToYear", "Source", "SourceUrl", "IsPublished" FROM coaching.curriculum_versions) x),
  'lessons', (SELECT coalesce(jsonb_agg(to_jsonb(x) ORDER BY x."Id"), '[]'::jsonb)
    FROM (SELECT "Id", "Source", "SourceId", "Name", "GradeNumber", "ExamCode", "CurriculumVersionId", "IsActive" FROM coaching.study_catalog_lessons) x),
  'units', (SELECT coalesce(jsonb_agg(to_jsonb(x) ORDER BY x."Id"), '[]'::jsonb)
    FROM (SELECT "Id", "Source", "SourceId", "LessonId", "Name", "DisplayOrder", "IsActive" FROM coaching.study_catalog_units) x),
  'topics', (SELECT coalesce(jsonb_agg(to_jsonb(x) ORDER BY x."Id"), '[]'::jsonb)
    FROM (SELECT "Id", "Source", "SourceId", "LessonId", "UnitId", "ParentId", "Name", "DisplayOrder", "IsActive", "EstimatedMinutes", "YieldWeight" FROM coaching.study_catalog_topics) x),
  'officialEditions', (SELECT coalesce(jsonb_agg(to_jsonb(x) ORDER BY x."Id"), '[]'::jsonb)
    FROM (SELECT "Id", "Code", "ExamCode", "GradeNumber", "SubjectName", "AcademicYearStart", "AcademicYearEnd", "SourceUrl", "DocumentSha256", "ScopeEvidenceUrl", "PackageSha256" FROM coaching.official_curriculum_editions) x),
  'officialTopics', (SELECT coalesce(jsonb_agg(to_jsonb(x) ORDER BY x."Id"), '[]'::jsonb)
    FROM (SELECT "Id", "EditionId", "Code", "Name", "OutcomeCount", "LessonPeriods" FROM coaching.official_curriculum_topics) x),
  'outcomes', (SELECT coalesce(jsonb_agg(to_jsonb(x) ORDER BY x."Id"), '[]'::jsonb)
    FROM (SELECT "Id", "EditionId", "OfficialTopicId", NULL::uuid AS "ParentOutcomeId", "Code", "Name", "Notes", "SourcePage", "SourceKind", "SourceUrl", "DisplayOrder", "IsArchived" FROM coaching.study_catalog_outcomes) x),
  'outcomeSources', (SELECT coalesce(jsonb_agg(to_jsonb(x) ORDER BY x."Id"), '[]'::jsonb)
    FROM (SELECT "Id", "OutcomeId", "Source", "SourceId" FROM coaching.study_catalog_outcome_sources) x),
  'topicOutcomes', (SELECT coalesce(jsonb_agg(to_jsonb(x) ORDER BY x."TopicId", x."OutcomeId"), '[]'::jsonb)
    FROM (SELECT "TopicId", "OutcomeId", "IsApproved", "IsRejected", "Evidence", "ReviewedBy", "ReviewedAt" FROM coaching.study_catalog_topic_outcomes) x),
  'yksScopes', (SELECT coalesce(jsonb_agg(to_jsonb(x) ORDER BY x."TopicId", x."ScoreType", x."TestCode"), '[]'::jsonb)
    FROM (SELECT "TopicId", "ScoreType", "TestCode", "ExamCode", "ForeignLanguage", "Evidence", "ExcludedOutcomeIds" FROM coaching.study_catalog_yks_scopes) x),
  'editionLessonBindings', (SELECT coalesce(jsonb_agg(to_jsonb(x) ORDER BY x."EditionId", x."LessonId"), '[]'::jsonb)
    FROM (SELECT "EditionId", "LessonId" FROM coaching.official_curriculum_lesson_bindings) x),
  'examSessions', (SELECT coalesce(jsonb_agg(to_jsonb(x) ORDER BY x."Id"), '[]'::jsonb)
    FROM (SELECT "Id", "ExamId", "Date", "Label", "ApplicationStart", "ApplicationEnd" FROM coaching.study_catalog_exam_sessions) x),
  'durationEstimates', (SELECT coalesce(jsonb_agg(to_jsonb(x) ORDER BY x."Id"), '[]'::jsonb)
    FROM (SELECT "Id", "OutcomeId", "Number", "LearningMinutes", "PracticeMinutes", "CheckMinutes", "Method", "Confidence", "Evidence", "ReviewedBy", "ReviewedAt", "IsPublished" FROM coaching.outcome_duration_estimates) x),
  'topicOutcomeShares', (SELECT coalesce(jsonb_agg(to_jsonb(x) ORDER BY x."TopicId", x."OutcomeId", x."EstimateId"), '[]'::jsonb)
    FROM (SELECT "TopicId", "OutcomeId", "EstimateId", "LearningMinutes", "PracticeMinutes", "CheckMinutes", "ScopeDescription" FROM coaching.study_catalog_topic_outcome_shares) x)
)::text;
COMMIT;
