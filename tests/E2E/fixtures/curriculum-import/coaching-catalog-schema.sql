-- The Koçluk catalog tables as the coaching migrations create them (schema "coaching", column names = property
-- names), reduced to what content-packs/curriculum-import/v1/export.sql reads plus the Koçluk-only columns it must
-- leave out. Used only by tests/E2E/curriculum-import.postgres.test.mjs.
CREATE SCHEMA IF NOT EXISTS coaching;
CREATE TABLE coaching.study_catalog_exams ("Id" uuid PRIMARY KEY, "Code" varchar(10) NOT NULL UNIQUE, "Name" varchar(300) NOT NULL,
  "DisplayOrder" integer NOT NULL, "IsActive" boolean NOT NULL);
CREATE TABLE coaching.study_catalog_exam_sessions ("Id" uuid PRIMARY KEY, "ExamId" uuid NOT NULL REFERENCES coaching.study_catalog_exams ("Id"),
  "Date" date NOT NULL, "Label" varchar(100) NOT NULL, "ApplicationStart" date, "ApplicationEnd" date);
CREATE TABLE coaching.curriculum_versions ("Id" uuid PRIMARY KEY, "Code" varchar(100) NOT NULL UNIQUE, "Name" varchar(300) NOT NULL,
  "VersionLabel" varchar(100) NOT NULL, "ValidFromYear" integer NOT NULL, "ValidToYear" integer NOT NULL, "Source" varchar(300) NOT NULL,
  "SourceUrl" varchar(1000), "IsPublished" boolean NOT NULL, "Version" integer NOT NULL DEFAULT 1, "CreatedAt" timestamptz NOT NULL DEFAULT now(),
  "CreatedBy" text, "UpdatedAt" timestamptz, "UpdatedBy" text);
CREATE TABLE coaching.study_catalog_lessons ("Id" uuid PRIMARY KEY, "Source" varchar(100) NOT NULL, "SourceId" varchar(100) NOT NULL,
  "Name" varchar(300) NOT NULL, "GradeNumber" integer, "ExamCode" varchar(10) REFERENCES coaching.study_catalog_exams ("Code"),
  "CurriculumVersionId" uuid REFERENCES coaching.curriculum_versions ("Id"), "IsActive" boolean NOT NULL, UNIQUE ("Source", "SourceId"));
CREATE TABLE coaching.study_catalog_units ("Id" uuid PRIMARY KEY, "Source" varchar(100) NOT NULL, "SourceId" varchar(100) NOT NULL,
  "LessonId" uuid NOT NULL REFERENCES coaching.study_catalog_lessons ("Id"), "Name" varchar(300) NOT NULL, "DisplayOrder" integer,
  "IsActive" boolean NOT NULL, UNIQUE ("Source", "SourceId"), UNIQUE ("Id", "LessonId"));
-- Koçluk's composite keys (StudyCatalogConfigurations): a topic points at its unit and lesson, a sub topic at its parent, unit
-- and lesson together; ON DELETE RESTRICT, ON UPDATE NO ACTION (checked when the statement ends).
CREATE TABLE coaching.study_catalog_topics ("Id" uuid PRIMARY KEY, "Source" varchar(100) NOT NULL, "SourceId" varchar(100) NOT NULL,
  "LessonId" uuid NOT NULL, "UnitId" uuid NOT NULL, "ParentId" uuid, "Name" varchar(300) NOT NULL, "DisplayOrder" integer,
  "EstimatedMinutes" integer, "IsActive" boolean NOT NULL, "YieldWeight" integer NOT NULL DEFAULT 3, UNIQUE ("Source", "SourceId"),
  UNIQUE ("Id", "UnitId", "LessonId"),
  FOREIGN KEY ("UnitId", "LessonId") REFERENCES coaching.study_catalog_units ("Id", "LessonId") ON DELETE RESTRICT,
  FOREIGN KEY ("ParentId", "UnitId", "LessonId") REFERENCES coaching.study_catalog_topics ("Id", "UnitId", "LessonId") ON DELETE RESTRICT);
CREATE TABLE coaching.official_curriculum_editions ("Id" uuid PRIMARY KEY, "Code" varchar(100) NOT NULL UNIQUE, "ExamCode" varchar(10) NOT NULL,
  "GradeNumber" integer, "SubjectName" varchar(300) NOT NULL, "AcademicYearStart" integer NOT NULL, "AcademicYearEnd" integer NOT NULL,
  "SourceUrl" varchar(1000) NOT NULL, "DocumentSha256" varchar(64) NOT NULL, "ScopeEvidenceUrl" varchar(1000) NOT NULL, "PackageSha256" varchar(64) NOT NULL);
CREATE TABLE coaching.official_curriculum_topics ("Id" uuid PRIMARY KEY, "EditionId" uuid NOT NULL REFERENCES coaching.official_curriculum_editions ("Id"),
  "Code" varchar(100) NOT NULL, "Name" varchar(300) NOT NULL, "OutcomeCount" integer NOT NULL, "LessonPeriods" integer, UNIQUE ("EditionId", "Code"), UNIQUE ("Id", "EditionId"));
CREATE TABLE coaching.study_catalog_outcomes ("Id" uuid PRIMARY KEY, "EditionId" uuid NOT NULL REFERENCES coaching.official_curriculum_editions ("Id"),
  "OfficialTopicId" uuid NOT NULL, "Code" varchar(100) NOT NULL, "Name" varchar(2000) NOT NULL,
  "Notes" varchar(8000) NOT NULL, "SourcePage" integer, "SourceKind" varchar(20) NOT NULL DEFAULT 'Official', "SourceUrl" varchar(1000),
  "DisplayOrder" integer NOT NULL, "IsArchived" boolean NOT NULL, UNIQUE ("EditionId", "Code"),
  FOREIGN KEY ("OfficialTopicId", "EditionId") REFERENCES coaching.official_curriculum_topics ("Id", "EditionId") ON DELETE RESTRICT);
-- Koçluk's study records keep an outcome's text from before an edit.
CREATE TABLE coaching.study_plan_task_outcomes ("TaskId" uuid NOT NULL, "OutcomeId" uuid NOT NULL REFERENCES coaching.study_catalog_outcomes ("Id"),
  "CodeSnapshot" varchar(100), "NameSnapshot" varchar(2000), PRIMARY KEY ("TaskId", "OutcomeId"));
CREATE TABLE coaching.study_catalog_outcome_sources ("Id" uuid PRIMARY KEY, "OutcomeId" uuid NOT NULL REFERENCES coaching.study_catalog_outcomes ("Id"),
  "Source" varchar(100) NOT NULL, "SourceId" varchar(100) NOT NULL, UNIQUE ("Source", "SourceId"));
CREATE TABLE coaching.study_catalog_topic_outcomes ("TopicId" uuid NOT NULL REFERENCES coaching.study_catalog_topics ("Id"),
  "OutcomeId" uuid NOT NULL REFERENCES coaching.study_catalog_outcomes ("Id"), "IsApproved" boolean NOT NULL, "IsRejected" boolean NOT NULL,
  "Evidence" varchar(2000) NOT NULL, "ReviewedBy" uuid, "ReviewedAt" timestamptz, PRIMARY KEY ("TopicId", "OutcomeId"));
CREATE TABLE coaching.study_catalog_yks_scopes ("TopicId" uuid NOT NULL REFERENCES coaching.study_catalog_topics ("Id"), "ExamCode" varchar(10) NOT NULL,
  "ScoreType" varchar(10) NOT NULL, "TestCode" varchar(40) NOT NULL, "ForeignLanguage" varchar(30), "Evidence" varchar(2000) NOT NULL,
  "ExcludedOutcomeIds" uuid[] NOT NULL, PRIMARY KEY ("TopicId", "ScoreType", "TestCode"));
CREATE TABLE coaching.official_curriculum_lesson_bindings ("EditionId" uuid NOT NULL REFERENCES coaching.official_curriculum_editions ("Id"),
  "LessonId" uuid NOT NULL REFERENCES coaching.study_catalog_lessons ("Id"), PRIMARY KEY ("EditionId", "LessonId"));
-- Study data that describes the curriculum (decision 07.12.2026): exported to curriculum-service with the same ids.
CREATE TABLE coaching.outcome_duration_estimates ("Id" uuid PRIMARY KEY, "OutcomeId" uuid NOT NULL REFERENCES coaching.study_catalog_outcomes ("Id"),
  "Number" integer NOT NULL, "LearningMinutes" integer NOT NULL, "PracticeMinutes" integer NOT NULL, "CheckMinutes" integer NOT NULL,
  "Method" varchar(40) NOT NULL, "Confidence" varchar(20) NOT NULL, "Evidence" varchar(2000) NOT NULL, "ReviewedBy" uuid,
  "ReviewedAt" timestamp with time zone, "IsPublished" boolean NOT NULL, UNIQUE ("OutcomeId", "Number"), UNIQUE ("Id", "OutcomeId"));
CREATE TABLE coaching.study_catalog_topic_outcome_shares ("TopicId" uuid NOT NULL, "OutcomeId" uuid NOT NULL, "EstimateId" uuid NOT NULL,
  "LearningMinutes" integer NOT NULL, "PracticeMinutes" integer NOT NULL, "CheckMinutes" integer NOT NULL, "ScopeDescription" varchar(2000) NOT NULL,
  PRIMARY KEY ("TopicId", "OutcomeId", "EstimateId"),
  FOREIGN KEY ("TopicId", "OutcomeId") REFERENCES coaching.study_catalog_topic_outcomes ("TopicId", "OutcomeId") ON DELETE RESTRICT,
  FOREIGN KEY ("EstimateId", "OutcomeId") REFERENCES coaching.outcome_duration_estimates ("Id", "OutcomeId") ON DELETE RESTRICT);
-- Targets and placement (ADR-003 B2), as Koçluk's EF model maps them; the target import pack exports these.
CREATE TABLE coaching.target_catalog (
  "Id" uuid PRIMARY KEY, "CatalogType" character varying(30) NOT NULL, "Source" character varying(100) NOT NULL,
  "SourceId" character varying(100) NOT NULL, "Name" character varying(300) NOT NULL, "City" character varying(300),
  "District" character varying(300), "ScoreType" character varying(30), "InstitutionType" character varying(300),
  "Language" character varying(300), "Field" character varying(300), "Quota" integer, "Placed" integer,
  "MinimumScore" numeric(12,5), "MaximumScore" numeric(12,5), "Rank" integer, "Percentile" numeric(7,4),
  "Scholarship" character varying(300), "EducationType" character varying(300), "CatalogYear" integer, "PlacementYear" integer,
  "PlacementStage" character varying(40), "SourceUrl" character varying(2000), "UpdatedAt" timestamp with time zone,
  "IsActive" boolean NOT NULL, "InstitutionName" character varying(300), "ProgramCode" character varying(50),
  "FacultyName" character varying(300), "Degree" character varying(20), "ProvinceId" character varying(20), "DistrictId" character varying(20));
CREATE TABLE coaching.score_models (
  "Id" uuid PRIMARY KEY, "Year" integer NOT NULL, "ScoreType" character varying(10) NOT NULL, "BaseScore" numeric(8,3) NOT NULL,
  "DiplomaWeight" numeric(6,4) NOT NULL, "CoefficientsJson" jsonb NOT NULL, "RanksJson" jsonb NOT NULL, "UncertaintyShare" numeric(6,4) NOT NULL,
  "UncertaintyCap" numeric(8,3), "ImportedByUserId" uuid NOT NULL, "ImportedAt" timestamp with time zone NOT NULL,
  "CreatedAt" timestamp with time zone NOT NULL, "CreatedBy" text, "UpdatedAt" timestamp with time zone, "UpdatedBy" text);
CREATE TABLE coaching.score_model_versions (
  "Id" uuid PRIMARY KEY, "UploadId" uuid NOT NULL, "Year" integer NOT NULL, "ScoreType" character varying(10) NOT NULL,
  "Action" character varying(10) NOT NULL, "BaseScore" numeric(8,3) NOT NULL, "DiplomaWeight" numeric(6,4) NOT NULL,
  "CoefficientsJson" jsonb NOT NULL, "RanksJson" jsonb NOT NULL, "UncertaintyShare" numeric(6,4) NOT NULL, "UncertaintyCap" numeric(8,3),
  "RankRows" integer NOT NULL, "FileSha256" character varying(64), "Reason" character varying(500), "ActorUserId" uuid NOT NULL,
  "CreatedAt" timestamp with time zone NOT NULL, "RestoredFromId" uuid);
