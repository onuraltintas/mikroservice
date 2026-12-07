-- Generated from the same model spec as Curriculum.Infrastructure/Migrations/20261207130000_InitialCurriculum.
-- Used only by tests/E2E/curriculum-import.postgres.test.mjs to rehearse the import pack without the .NET host.
CREATE SCHEMA IF NOT EXISTS curriculum;
CREATE TABLE curriculum.exams (
  "Id" uuid NOT NULL,
  "Code" character varying(10) NOT NULL,
  "Name" character varying(300) NOT NULL,
  "DisplayOrder" integer NOT NULL,
  "IsActive" boolean NOT NULL,
  CONSTRAINT "PK_exams" PRIMARY KEY ("Id"),
  CONSTRAINT ck_exam_order CHECK ("DisplayOrder" >= 0)
);
CREATE UNIQUE INDEX "IX_exams_Code" ON curriculum.exams ("Code");
INSERT INTO curriculum.exams ("Id", "Code", "Name", "DisplayOrder", "IsActive") VALUES
  ('f0ca1000-0000-4000-8000-000000000001', 'LGS', 'Liselere Geçiş Sistemi', 0, TRUE),
  ('f0ca1000-0000-4000-8000-000000000002', 'TYT', 'Temel Yeterlilik Testi', 1, TRUE),
  ('f0ca1000-0000-4000-8000-000000000003', 'AYT', 'Alan Yeterlilik Testleri', 2, TRUE),
  ('f0ca1000-0000-4000-8000-000000000004', 'YDT', 'Yabancı Dil Testi', 3, TRUE),
  ('f0ca1000-0000-4000-8000-000000000005', 'TDP', 'Temel Destek Paketleri', 4, TRUE);
CREATE TABLE curriculum.versions (
  "Id" uuid NOT NULL,
  "Code" character varying(100) NOT NULL,
  "Name" character varying(300) NOT NULL,
  "VersionLabel" character varying(100) NOT NULL,
  "ValidFromYear" integer NOT NULL,
  "ValidToYear" integer NOT NULL,
  "Source" character varying(300) NOT NULL,
  "SourceUrl" character varying(1000),
  "IsPublished" boolean NOT NULL,
  CONSTRAINT "PK_versions" PRIMARY KEY ("Id"),
  CONSTRAINT ck_version_years CHECK ("ValidFromYear" BETWEEN 2000 AND 2200 AND "ValidToYear" BETWEEN "ValidFromYear" AND 2200)
);
CREATE UNIQUE INDEX "IX_versions_Code" ON curriculum.versions ("Code");
CREATE TABLE curriculum.lessons (
  "Id" uuid NOT NULL,
  "Source" character varying(100) NOT NULL,
  "SourceId" character varying(100) NOT NULL,
  "Name" character varying(300) NOT NULL,
  "GradeNumber" integer,
  "ExamCode" character varying(10),
  "CurriculumVersionId" uuid,
  "IsActive" boolean NOT NULL,
  CONSTRAINT "PK_lessons" PRIMARY KEY ("Id"),
  CONSTRAINT ck_lesson_grade CHECK ("GradeNumber" IS NULL OR "GradeNumber" BETWEEN 1 AND 12),
  CONSTRAINT "FK_lessons_versions_CurriculumVersionId" FOREIGN KEY ("CurriculumVersionId") REFERENCES curriculum.versions ("Id") ON DELETE RESTRICT
);
CREATE UNIQUE INDEX "IX_lessons_Source_SourceId" ON curriculum.lessons ("Source", "SourceId");
CREATE INDEX "IX_lessons_IsActive_GradeNumber_ExamCode" ON curriculum.lessons ("IsActive", "GradeNumber", "ExamCode");
CREATE INDEX "IX_lessons_CurriculumVersionId" ON curriculum.lessons ("CurriculumVersionId");
CREATE TABLE curriculum.units (
  "Id" uuid NOT NULL,
  "Source" character varying(100) NOT NULL,
  "SourceId" character varying(100) NOT NULL,
  "LessonId" uuid NOT NULL,
  "Name" character varying(300) NOT NULL,
  "DisplayOrder" integer,
  "IsActive" boolean NOT NULL,
  CONSTRAINT "PK_units" PRIMARY KEY ("Id"),
  CONSTRAINT ck_unit_order CHECK ("DisplayOrder" IS NULL OR "DisplayOrder" >= 0),
  CONSTRAINT "FK_units_lessons_LessonId" FOREIGN KEY ("LessonId") REFERENCES curriculum.lessons ("Id") ON DELETE RESTRICT
);
CREATE UNIQUE INDEX "IX_units_Source_SourceId" ON curriculum.units ("Source", "SourceId");
CREATE INDEX "IX_units_LessonId" ON curriculum.units ("LessonId");
CREATE TABLE curriculum.topics (
  "Id" uuid NOT NULL,
  "Source" character varying(100) NOT NULL,
  "SourceId" character varying(100) NOT NULL,
  "LessonId" uuid NOT NULL,
  "UnitId" uuid NOT NULL,
  "ParentId" uuid,
  "Name" character varying(300) NOT NULL,
  "DisplayOrder" integer,
  "IsActive" boolean NOT NULL,
  "EstimatedMinutes" integer,
  "YieldWeight" integer NOT NULL,
  CONSTRAINT "PK_topics" PRIMARY KEY ("Id"),
  CONSTRAINT ck_topic_order CHECK ("DisplayOrder" IS NULL OR "DisplayOrder" >= 0),
  CONSTRAINT ck_topic_parent CHECK ("ParentId" IS NULL OR "ParentId" <> "Id"),
  CONSTRAINT "FK_topics_lessons_LessonId" FOREIGN KEY ("LessonId") REFERENCES curriculum.lessons ("Id") ON DELETE RESTRICT,
  CONSTRAINT "FK_topics_units_UnitId" FOREIGN KEY ("UnitId") REFERENCES curriculum.units ("Id") ON DELETE RESTRICT,
  CONSTRAINT "FK_topics_topics_ParentId" FOREIGN KEY ("ParentId") REFERENCES curriculum.topics ("Id") ON DELETE RESTRICT
);
CREATE UNIQUE INDEX "IX_topics_Source_SourceId" ON curriculum.topics ("Source", "SourceId");
CREATE INDEX "IX_topics_LessonId_IsActive_DisplayOrder" ON curriculum.topics ("LessonId", "IsActive", "DisplayOrder");
CREATE INDEX "IX_topics_UnitId" ON curriculum.topics ("UnitId");
CREATE INDEX "IX_topics_ParentId" ON curriculum.topics ("ParentId");
CREATE TABLE curriculum.official_editions (
  "Id" uuid NOT NULL,
  "Code" character varying(100) NOT NULL,
  "ExamCode" character varying(10) NOT NULL,
  "GradeNumber" integer,
  "SubjectName" character varying(300) NOT NULL,
  "AcademicYearStart" integer NOT NULL,
  "AcademicYearEnd" integer NOT NULL,
  "SourceUrl" character varying(1000) NOT NULL,
  "DocumentSha256" character varying(64) NOT NULL,
  "ScopeEvidenceUrl" character varying(1000) NOT NULL,
  "PackageSha256" character varying(64) NOT NULL,
  CONSTRAINT "PK_official_editions" PRIMARY KEY ("Id"),
  CONSTRAINT ck_edition_scope CHECK (("GradeNumber" IS NULL OR "GradeNumber" BETWEEN 1 AND 12) AND "AcademicYearStart" BETWEEN 2000 AND 2200 AND "AcademicYearEnd" BETWEEN "AcademicYearStart" AND 2200)
);
CREATE UNIQUE INDEX "IX_official_editions_Code" ON curriculum.official_editions ("Code");
CREATE TABLE curriculum.official_topics (
  "Id" uuid NOT NULL,
  "EditionId" uuid NOT NULL,
  "Code" character varying(100) NOT NULL,
  "Name" character varying(300) NOT NULL,
  "OutcomeCount" integer NOT NULL,
  "LessonPeriods" integer,
  CONSTRAINT "PK_official_topics" PRIMARY KEY ("Id"),
  CONSTRAINT ck_official_topic_budget CHECK ("OutcomeCount" BETWEEN 1 AND 500 AND ("LessonPeriods" IS NULL OR "LessonPeriods" BETWEEN 1 AND 500)),
  CONSTRAINT "FK_official_topics_official_editions_EditionId" FOREIGN KEY ("EditionId") REFERENCES curriculum.official_editions ("Id") ON DELETE RESTRICT
);
CREATE UNIQUE INDEX "IX_official_topics_EditionId_Code" ON curriculum.official_topics ("EditionId", "Code");
CREATE TABLE curriculum.outcomes (
  "Id" uuid NOT NULL,
  "EditionId" uuid NOT NULL,
  "OfficialTopicId" uuid NOT NULL,
  "ParentOutcomeId" uuid,
  "Code" character varying(100) NOT NULL,
  "Name" character varying(2000) NOT NULL,
  "Notes" character varying(8000) NOT NULL,
  "SourcePage" integer,
  "SourceKind" character varying(20) NOT NULL,
  "SourceUrl" character varying(1000),
  "DisplayOrder" integer NOT NULL,
  "IsArchived" boolean NOT NULL,
  CONSTRAINT "PK_outcomes" PRIMARY KEY ("Id"),
  CONSTRAINT ck_outcome_parent CHECK ("ParentOutcomeId" IS NULL OR "ParentOutcomeId" <> "Id"),
  CONSTRAINT ck_outcome_source CHECK (("SourcePage" IS NULL OR "SourcePage" > 0) AND "DisplayOrder" > 0 AND "SourceKind" IN ('Official','ExamSkill') AND ("SourceKind" <> 'Official' OR "SourcePage" IS NOT NULL) AND ("SourceKind" <> 'ExamSkill' OR "SourceUrl" IS NOT NULL)),
  CONSTRAINT "FK_outcomes_official_editions_EditionId" FOREIGN KEY ("EditionId") REFERENCES curriculum.official_editions ("Id") ON DELETE RESTRICT,
  CONSTRAINT "FK_outcomes_official_topics_OfficialTopicId" FOREIGN KEY ("OfficialTopicId") REFERENCES curriculum.official_topics ("Id") ON DELETE RESTRICT,
  CONSTRAINT "FK_outcomes_outcomes_ParentOutcomeId" FOREIGN KEY ("ParentOutcomeId") REFERENCES curriculum.outcomes ("Id") ON DELETE RESTRICT
);
CREATE UNIQUE INDEX "IX_outcomes_EditionId_Code" ON curriculum.outcomes ("EditionId", "Code");
CREATE INDEX "IX_outcomes_OfficialTopicId" ON curriculum.outcomes ("OfficialTopicId");
CREATE INDEX "IX_outcomes_ParentOutcomeId" ON curriculum.outcomes ("ParentOutcomeId");
CREATE TABLE curriculum.outcome_sources (
  "Id" uuid NOT NULL,
  "OutcomeId" uuid NOT NULL,
  "Source" character varying(100) NOT NULL,
  "SourceId" character varying(100) NOT NULL,
  CONSTRAINT "PK_outcome_sources" PRIMARY KEY ("Id"),
  CONSTRAINT "FK_outcome_sources_outcomes_OutcomeId" FOREIGN KEY ("OutcomeId") REFERENCES curriculum.outcomes ("Id") ON DELETE RESTRICT
);
CREATE UNIQUE INDEX "IX_outcome_sources_Source_SourceId" ON curriculum.outcome_sources ("Source", "SourceId");
CREATE INDEX "IX_outcome_sources_OutcomeId" ON curriculum.outcome_sources ("OutcomeId");
CREATE TABLE curriculum.topic_outcomes (
  "TopicId" uuid NOT NULL,
  "OutcomeId" uuid NOT NULL,
  "IsApproved" boolean NOT NULL,
  "IsRejected" boolean NOT NULL,
  "Evidence" character varying(2000) NOT NULL,
  "ReviewedBy" uuid,
  "ReviewedAt" timestamp with time zone,
  CONSTRAINT "PK_topic_outcomes" PRIMARY KEY ("TopicId", "OutcomeId"),
  CONSTRAINT ck_topic_outcome_review_state CHECK (NOT ("IsApproved" AND "IsRejected")),
  CONSTRAINT "FK_topic_outcomes_topics_TopicId" FOREIGN KEY ("TopicId") REFERENCES curriculum.topics ("Id") ON DELETE RESTRICT,
  CONSTRAINT "FK_topic_outcomes_outcomes_OutcomeId" FOREIGN KEY ("OutcomeId") REFERENCES curriculum.outcomes ("Id") ON DELETE RESTRICT
);
CREATE INDEX "IX_topic_outcomes_OutcomeId" ON curriculum.topic_outcomes ("OutcomeId");
CREATE TABLE curriculum.yks_scopes (
  "TopicId" uuid NOT NULL,
  "ScoreType" character varying(10) NOT NULL,
  "TestCode" character varying(40) NOT NULL,
  "ExamCode" character varying(10) NOT NULL,
  "ForeignLanguage" character varying(30),
  "Evidence" character varying(2000) NOT NULL,
  "ExcludedOutcomeIds" uuid[] NOT NULL,
  CONSTRAINT "PK_yks_scopes" PRIMARY KEY ("TopicId", "ScoreType", "TestCode"),
  CONSTRAINT ck_yks_scope CHECK ("ExamCode" IN ('TYT','AYT','YDT') AND "ScoreType" IN ('TYT','SAY','EA','SOZ','DIL') AND ("ExamCode" <> 'AYT' OR "ScoreType" IN ('SAY','EA','SOZ')) AND (("ExamCode" = 'YDT' AND "ScoreType" = 'DIL' AND "ForeignLanguage" IS NOT NULL AND "ForeignLanguage" = 'English') OR ("ExamCode" <> 'YDT' AND "ForeignLanguage" IS NULL))),
  CONSTRAINT "FK_yks_scopes_topics_TopicId" FOREIGN KEY ("TopicId") REFERENCES curriculum.topics ("Id") ON DELETE RESTRICT
);
CREATE INDEX "IX_yks_scopes_ScoreType_ExamCode_ForeignLanguage" ON curriculum.yks_scopes ("ScoreType", "ExamCode", "ForeignLanguage");
CREATE TABLE curriculum.edition_lesson_bindings (
  "EditionId" uuid NOT NULL,
  "LessonId" uuid NOT NULL,
  CONSTRAINT "PK_edition_lesson_bindings" PRIMARY KEY ("EditionId", "LessonId"),
  CONSTRAINT "FK_edition_lesson_bindings_official_editions_EditionId" FOREIGN KEY ("EditionId") REFERENCES curriculum.official_editions ("Id") ON DELETE RESTRICT,
  CONSTRAINT "FK_edition_lesson_bindings_lessons_LessonId" FOREIGN KEY ("LessonId") REFERENCES curriculum.lessons ("Id") ON DELETE RESTRICT
);
CREATE INDEX "IX_edition_lesson_bindings_LessonId" ON curriculum.edition_lesson_bindings ("LessonId");
CREATE TABLE curriculum.exam_sessions (
  "Id" uuid NOT NULL,
  "ExamId" uuid NOT NULL,
  "Date" date NOT NULL,
  "Label" character varying(100) NOT NULL,
  "ApplicationStart" date,
  "ApplicationEnd" date,
  CONSTRAINT "PK_exam_sessions" PRIMARY KEY ("Id"),
  CONSTRAINT "FK_exam_sessions_exams_ExamId" FOREIGN KEY ("ExamId") REFERENCES curriculum.exams ("Id") ON DELETE RESTRICT
);
CREATE UNIQUE INDEX "IX_exam_sessions_ExamId_Date" ON curriculum.exam_sessions ("ExamId", "Date");
CREATE UNIQUE INDEX "IX_exam_sessions_ExamId_Label" ON curriculum.exam_sessions ("ExamId", "Label");
CREATE TABLE curriculum.outcome_duration_estimates (
  "Id" uuid NOT NULL,
  "OutcomeId" uuid NOT NULL,
  "Number" integer NOT NULL,
  "LearningMinutes" integer NOT NULL,
  "PracticeMinutes" integer NOT NULL,
  "CheckMinutes" integer NOT NULL,
  "Method" character varying(40) NOT NULL,
  "Confidence" character varying(20) NOT NULL,
  "Evidence" character varying(2000) NOT NULL,
  "ReviewedBy" uuid,
  "ReviewedAt" timestamp with time zone,
  "IsPublished" boolean NOT NULL,
  CONSTRAINT "PK_outcome_duration_estimates" PRIMARY KEY ("Id"),
  CONSTRAINT "FK_outcome_duration_estimates_outcomes_OutcomeId" FOREIGN KEY ("OutcomeId") REFERENCES curriculum.outcomes ("Id") ON DELETE RESTRICT
);
CREATE UNIQUE INDEX "IX_outcome_duration_estimates_OutcomeId_Number" ON curriculum.outcome_duration_estimates ("OutcomeId", "Number");
CREATE TABLE curriculum.topic_outcome_shares (
  "TopicId" uuid NOT NULL,
  "OutcomeId" uuid NOT NULL,
  "EstimateId" uuid NOT NULL,
  "LearningMinutes" integer NOT NULL,
  "PracticeMinutes" integer NOT NULL,
  "CheckMinutes" integer NOT NULL,
  "ScopeDescription" character varying(2000) NOT NULL,
  CONSTRAINT "PK_topic_outcome_shares" PRIMARY KEY ("TopicId", "OutcomeId", "EstimateId")
);
CREATE TABLE curriculum.target_programs (
  "Id" uuid NOT NULL,
  "Source" character varying(100) NOT NULL,
  "SourceId" character varying(100) NOT NULL,
  "Name" character varying(300) NOT NULL,
  "City" character varying(300),
  "District" character varying(300),
  "ScoreType" character varying(30),
  "InstitutionType" character varying(300),
  "Language" character varying(300),
  "Field" character varying(300),
  "Quota" integer,
  "Placed" integer,
  "MinimumScore" numeric(12,5),
  "MaximumScore" numeric(12,5),
  "Rank" integer,
  "Percentile" numeric(7,4),
  "Scholarship" character varying(300),
  "EducationType" character varying(300),
  "CatalogYear" integer,
  "ScoreYear" integer,
  "PlacementStage" character varying(40),
  "SourceUrl" character varying(2000),
  "UpdatedAt" timestamp with time zone,
  "IsActive" boolean NOT NULL,
  "UniversityName" character varying(300) NOT NULL,
  "ProgramCode" character varying(50),
  "FacultyName" character varying(300),
  "ProgramType" character varying(20),
  CONSTRAINT "PK_target_programs" PRIMARY KEY ("Id"),
  CONSTRAINT ck_target_program_values CHECK (("Quota" IS NULL OR "Quota" >= 0) AND ("Placed" IS NULL OR "Placed" >= 0) AND ("Rank" IS NULL OR "Rank" > 0) AND ("Percentile" IS NULL OR "Percentile" BETWEEN 0 AND 100) AND ("MinimumScore" IS NULL OR "MinimumScore" >= 0) AND ("MaximumScore" IS NULL OR "MaximumScore" >= 0) AND ("MinimumScore" IS NULL OR "MaximumScore" IS NULL OR "MinimumScore" <= "MaximumScore")),
  CONSTRAINT ck_target_program_year CHECK (("CatalogYear" IS NULL OR "CatalogYear" BETWEEN 2026 AND 2100) AND ("ScoreYear" IS NULL OR "ScoreYear" BETWEEN 1900 AND 2100)),
  CONSTRAINT ck_target_program_degree CHECK ("ProgramType" IS NULL OR "ProgramType" IN ('Associate','Bachelor')),
  CONSTRAINT ck_target_program_score_type CHECK ("ScoreType" IS NULL OR "ScoreType" IN ('TYT','SAY','EA','SOZ','YDT'))
);
CREATE UNIQUE INDEX "IX_target_programs_Source_SourceId" ON curriculum.target_programs ("Source", "SourceId");
CREATE UNIQUE INDEX "IX_target_programs_ProgramCode" ON curriculum.target_programs ("ProgramCode");
CREATE INDEX "IX_target_programs_IsActive_ScoreType" ON curriculum.target_programs ("IsActive", "ScoreType");
CREATE INDEX "IX_target_programs_IsActive_City" ON curriculum.target_programs ("IsActive", "City");
CREATE TABLE curriculum.target_schools (
  "Id" uuid NOT NULL,
  "Source" character varying(100) NOT NULL,
  "SourceId" character varying(100) NOT NULL,
  "Name" character varying(300) NOT NULL,
  "City" character varying(300),
  "District" character varying(300),
  "ScoreType" character varying(30),
  "InstitutionType" character varying(300),
  "Language" character varying(300),
  "Field" character varying(300),
  "Quota" integer,
  "Placed" integer,
  "MinimumScore" numeric(12,5),
  "MaximumScore" numeric(12,5),
  "Rank" integer,
  "Percentile" numeric(7,4),
  "Scholarship" character varying(300),
  "EducationType" character varying(300),
  "CatalogYear" integer,
  "ScoreYear" integer,
  "PlacementStage" character varying(40),
  "SourceUrl" character varying(2000),
  "UpdatedAt" timestamp with time zone,
  "IsActive" boolean NOT NULL,
  "ProvinceId" character varying(20),
  "DistrictId" character varying(20),
  CONSTRAINT "PK_target_schools" PRIMARY KEY ("Id"),
  CONSTRAINT ck_target_school_values CHECK (("Quota" IS NULL OR "Quota" >= 0) AND ("Placed" IS NULL OR "Placed" >= 0) AND ("Rank" IS NULL OR "Rank" > 0) AND ("Percentile" IS NULL OR "Percentile" BETWEEN 0 AND 100) AND ("MinimumScore" IS NULL OR "MinimumScore" >= 0) AND ("MaximumScore" IS NULL OR "MaximumScore" >= 0) AND ("MinimumScore" IS NULL OR "MaximumScore" IS NULL OR "MinimumScore" <= "MaximumScore")),
  CONSTRAINT ck_target_school_year CHECK (("CatalogYear" IS NULL OR "CatalogYear" BETWEEN 2026 AND 2100) AND ("ScoreYear" IS NULL OR "ScoreYear" BETWEEN 1900 AND 2100)),
  CONSTRAINT ck_target_school CHECK ("City" IS NOT NULL AND "District" IS NOT NULL AND "ScoreType" = 'LGS' AND ("MinimumScore" IS NULL OR "MinimumScore" <= 500) AND ("MaximumScore" IS NULL OR "MaximumScore" <= 500)),
  CONSTRAINT ck_target_school_location_pair CHECK (("ProvinceId" IS NULL AND "DistrictId" IS NULL) OR ("ProvinceId" IS NOT NULL AND "DistrictId" IS NOT NULL))
);
CREATE UNIQUE INDEX "IX_target_schools_Source_SourceId" ON curriculum.target_schools ("Source", "SourceId");
CREATE INDEX "IX_target_schools_IsActive_City_District" ON curriculum.target_schools ("IsActive", "City", "District");
CREATE TABLE curriculum.score_models (
  "Id" uuid NOT NULL,
  "Year" integer NOT NULL,
  "ScoreType" character varying(10) NOT NULL,
  "BaseScore" numeric(8,3) NOT NULL,
  "DiplomaWeight" numeric(6,4) NOT NULL,
  "CoefficientsJson" jsonb NOT NULL,
  "RanksJson" jsonb NOT NULL,
  "UncertaintyShare" numeric(6,4) NOT NULL,
  "UncertaintyCap" numeric(8,3),
  "ImportedByUserId" uuid NOT NULL,
  "ImportedAt" timestamp with time zone NOT NULL,
  "CreatedAt" timestamp with time zone NOT NULL,
  "UpdatedAt" timestamp with time zone,
  CONSTRAINT "PK_score_models" PRIMARY KEY ("Id"),
  CONSTRAINT ck_score_model_type CHECK ("ScoreType" IN ('LGS', 'TYT', 'SAY', 'EA', 'SOZ', 'DIL', 'P1', 'P2_TUR', 'P2_IMAT', 'P2_FEN', 'P2_SOS', 'P2_TDE', 'P2_TAR', 'P2_COG', 'P2_MAT', 'P2_FIZ', 'P2_KIM', 'P2_BIO', 'P2_REH', 'P2_SINIF', 'P2_OKUL', 'P2_BED', 'P2_OZEL', 'P2_16', 'P2_17')),
  CONSTRAINT ck_score_model_year CHECK ("Year" BETWEEN 2018 AND 2100)
);
CREATE UNIQUE INDEX "IX_score_models_ScoreType_Year" ON curriculum.score_models ("ScoreType", "Year");
CREATE TABLE curriculum.score_model_versions (
  "Id" uuid NOT NULL,
  "UploadId" uuid NOT NULL,
  "Year" integer NOT NULL,
  "ScoreType" character varying(10) NOT NULL,
  "Action" character varying(10) NOT NULL,
  "BaseScore" numeric(8,3) NOT NULL,
  "DiplomaWeight" numeric(6,4) NOT NULL,
  "CoefficientsJson" jsonb NOT NULL,
  "RanksJson" jsonb NOT NULL,
  "UncertaintyShare" numeric(6,4) NOT NULL,
  "UncertaintyCap" numeric(8,3),
  "RankRows" integer NOT NULL,
  "FileSha256" character varying(64),
  "Reason" character varying(500),
  "ActorUserId" uuid NOT NULL,
  "CreatedAt" timestamp with time zone NOT NULL,
  "RestoredFromId" uuid,
  CONSTRAINT "PK_score_model_versions" PRIMARY KEY ("Id"),
  CONSTRAINT ck_score_model_version_type CHECK ("ScoreType" IN ('LGS', 'TYT', 'SAY', 'EA', 'SOZ', 'DIL', 'P1', 'P2_TUR', 'P2_IMAT', 'P2_FEN', 'P2_SOS', 'P2_TDE', 'P2_TAR', 'P2_COG', 'P2_MAT', 'P2_FIZ', 'P2_KIM', 'P2_BIO', 'P2_REH', 'P2_SINIF', 'P2_OKUL', 'P2_BED', 'P2_OZEL', 'P2_16', 'P2_17')),
  CONSTRAINT ck_score_model_version_action CHECK ("Action" IN ('Upload', 'Restore', 'Delete')),
  CONSTRAINT ck_score_model_version_year CHECK ("Year" BETWEEN 2018 AND 2100)
);
CREATE INDEX "IX_score_model_versions_Year_ScoreType_CreatedAt" ON curriculum.score_model_versions ("Year", "ScoreType", "CreatedAt");
CREATE INDEX "IX_score_model_versions_UploadId" ON curriculum.score_model_versions ("UploadId");
CREATE TABLE curriculum.target_audit (
  "Id" uuid NOT NULL,
  "At" timestamp with time zone NOT NULL,
  "By" uuid NOT NULL,
  "Action" character varying(40) NOT NULL,
  "Kind" character varying(20) NOT NULL,
  "EntityId" character varying(100) NOT NULL,
  "Label" character varying(300) NOT NULL,
  "Reason" character varying(500) NOT NULL,
  "Before" character varying(64),
  "After" character varying(64),
  CONSTRAINT "PK_target_audit" PRIMARY KEY ("Id"),
  CONSTRAINT ck_target_audit_kind CHECK ("Kind" IN ('Program', 'School', 'ScoreModel'))
);
CREATE INDEX "IX_target_audit_Kind_EntityId_At" ON curriculum.target_audit ("Kind", "EntityId", "At");
CREATE INDEX "IX_target_audit_At" ON curriculum.target_audit ("At");
CREATE TABLE curriculum.change_sets (
  "Sequence" bigint GENERATED BY DEFAULT AS IDENTITY NOT NULL,
  "PublishedAt" timestamp with time zone NOT NULL,
  "PublishedBy" uuid,
  "Summary" character varying(500) NOT NULL,
  "Payload" jsonb NOT NULL,
  CONSTRAINT "PK_change_sets" PRIMARY KEY ("Sequence")
);
