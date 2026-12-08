"""The curriculum-owned catalog lists shared by the import pack and shadow mode (ADR-003, steps 2 and 3).

Each generator imports this list; change it here, then rerun curriculum_import_gen.py and curriculum_shadow_gen.py.
"""

# (json key, coaching source table, curriculum table, [(column, sql type)], key columns, coaching select override)
T = [
 ("exams", "study_catalog_exams", "exams", [("Id","uuid"),("Code","varchar"),("Name","varchar"),("DisplayOrder","integer"),("IsActive","boolean")], ["Id"]),
 ("versions", "curriculum_versions", "versions", [("Id","uuid"),("Code","varchar"),("Name","varchar"),("VersionLabel","varchar"),("ValidFromYear","integer"),
   ("ValidToYear","integer"),("Source","varchar"),("SourceUrl","varchar"),("IsPublished","boolean")], ["Id"]),
 ("lessons", "study_catalog_lessons", "lessons", [("Id","uuid"),("Source","varchar"),("SourceId","varchar"),("Name","varchar"),("GradeNumber","integer"),
   ("ExamCode","varchar"),("CurriculumVersionId","uuid"),("IsActive","boolean")], ["Id"]),
 ("units", "study_catalog_units", "units", [("Id","uuid"),("Source","varchar"),("SourceId","varchar"),("LessonId","uuid"),("Name","varchar"),
   ("DisplayOrder","integer"),("IsActive","boolean")], ["Id"]),
 ("topics", "study_catalog_topics", "topics", [("Id","uuid"),("Source","varchar"),("SourceId","varchar"),("LessonId","uuid"),("UnitId","uuid"),
   ("ParentId","uuid"),("Name","varchar"),("DisplayOrder","integer"),("IsActive","boolean")], ["Id"]),
 ("officialEditions", "official_curriculum_editions", "official_editions", [("Id","uuid"),("Code","varchar"),("ExamCode","varchar"),("GradeNumber","integer"),
   ("SubjectName","varchar"),("AcademicYearStart","integer"),("AcademicYearEnd","integer"),("SourceUrl","varchar"),("DocumentSha256","varchar"),
   ("ScopeEvidenceUrl","varchar"),("PackageSha256","varchar")], ["Id"]),
 ("officialTopics", "official_curriculum_topics", "official_topics", [("Id","uuid"),("EditionId","uuid"),("Code","varchar"),("Name","varchar"),
   ("OutcomeCount","integer"),("LessonPeriods","integer")], ["Id"]),
 ("outcomes", "study_catalog_outcomes", "outcomes", [("Id","uuid"),("EditionId","uuid"),("OfficialTopicId","uuid"),("ParentOutcomeId","uuid"),("Code","varchar"),
   ("Name","varchar"),("Notes","varchar"),("SourcePage","integer"),("SourceKind","varchar"),("SourceUrl","varchar"),("DisplayOrder","integer"),
   ("IsArchived","boolean")], ["Id"]),
 ("outcomeSources", "study_catalog_outcome_sources", "outcome_sources", [("Id","uuid"),("OutcomeId","uuid"),("Source","varchar"),("SourceId","varchar")], ["Id"]),
 ("topicOutcomes", "study_catalog_topic_outcomes", "topic_outcomes", [("TopicId","uuid"),("OutcomeId","uuid"),("IsApproved","boolean"),("IsRejected","boolean"),
   ("Evidence","varchar"),("ReviewedBy","uuid"),("ReviewedAt","timestamptz")], ["TopicId","OutcomeId"]),
 ("yksScopes", "study_catalog_yks_scopes", "yks_scopes", [("TopicId","uuid"),("ScoreType","varchar"),("TestCode","varchar"),("ExamCode","varchar"),
   ("ForeignLanguage","varchar"),("Evidence","varchar"),("ExcludedOutcomeIds","uuid[]")], ["TopicId","ScoreType","TestCode"]),
 ("editionLessonBindings", "official_curriculum_lesson_bindings", "edition_lesson_bindings", [("EditionId","uuid"),("LessonId","uuid")], ["EditionId","LessonId"]),
]
