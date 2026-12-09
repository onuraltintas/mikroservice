-- ADR-003 rehearsal, step 1 (Koçluk database, BEFORE its new migrations): what will move and what points at it.
-- Writes only to the rehearsal schema of the rehearsal copy; prints counts only.
\set ON_ERROR_STOP on
SET client_min_messages = warning;
CREATE SCHEMA IF NOT EXISTS rehearsal;
DROP TABLE IF EXISTS rehearsal.moved_tables, rehearsal.catalog_links, rehearsal.curriculum_keys;
-- The tables Koçluk's B4c and B4c-2 migrations move to coaching_curriculum_backup.
CREATE TABLE rehearsal.moved_tables (name text PRIMARY KEY, curriculum_table text, rows_before bigint);
INSERT INTO rehearsal.moved_tables (name, curriculum_table) VALUES
  ('study_catalog_exams', 'exams'), ('study_catalog_exam_sessions', 'exam_sessions'), ('curriculum_versions', 'versions'),
  ('study_catalog_lessons', 'lessons'), ('study_catalog_units', 'units'), ('study_catalog_topics', 'topics'),
  ('official_curriculum_editions', 'official_editions'), ('official_curriculum_topics', 'official_topics'),
  ('study_catalog_outcomes', 'outcomes'), ('study_catalog_outcome_sources', 'outcome_sources'),
  ('study_catalog_topic_outcomes', 'topic_outcomes'), ('study_catalog_yks_scopes', 'yks_scopes'),
  ('official_curriculum_lesson_bindings', 'edition_lesson_bindings'), ('outcome_duration_estimates', 'outcome_duration_estimates'),
  ('study_catalog_topic_outcome_shares', 'topic_outcome_shares'), ('curriculum_shadow_runs', NULL), ('curriculum_sync_log', NULL),
  ('target_catalog', 'target_schools+target_programs'), ('score_models', 'score_models'), ('score_model_versions', 'score_model_versions');
-- Only the ones this copy has (the shadow and sync tables came with the B2 release and may be missing).
DELETE FROM rehearsal.moved_tables m WHERE to_regclass(format('coaching.%I', m.name)) IS NULL;
DO $$ DECLARE t record; n bigint; BEGIN
  FOR t IN SELECT name FROM rehearsal.moved_tables LOOP
    EXECUTE format('SELECT count(*) FROM coaching.%I', t.name) INTO n;
    UPDATE rehearsal.moved_tables SET rows_before = n WHERE name = t.name;
  END LOOP; END $$;

-- Every foreign key from a table that stays (student data) to a table that moves: after the release these ids must all be
-- found in the curriculum database.
CREATE TABLE rehearsal.catalog_links AS
SELECT row_number() OVER (ORDER BY src.relname, c.conname) AS n, c.conname AS name, src.relname::text AS source_table,
       array(SELECT a.attname::text FROM unnest(c.conkey) WITH ORDINALITY k(att, i) JOIN pg_attribute a ON a.attrelid = c.conrelid AND a.attnum = k.att ORDER BY k.i) AS source_columns,
       ref.relname::text AS ref_table,
       array(SELECT a.attname::text FROM unnest(c.confkey) WITH ORDINALITY k(att, i) JOIN pg_attribute a ON a.attrelid = c.confrelid AND a.attnum = k.att ORDER BY k.i) AS ref_columns
FROM pg_constraint c
JOIN pg_class src ON src.oid = c.conrelid JOIN pg_namespace sn ON sn.oid = src.relnamespace
JOIN pg_class ref ON ref.oid = c.confrelid JOIN pg_namespace rn ON rn.oid = ref.relnamespace
WHERE c.contype = 'f' AND sn.nspname = 'coaching' AND rn.nspname = 'coaching'
  AND ref.relname IN (SELECT name FROM rehearsal.moved_tables)
  AND src.relname NOT IN (SELECT name FROM rehearsal.moved_tables);
-- The links Koçluk's B4a and B4b migrations dropped (20261208100000, 20261208110000). If the backup already has those
-- migrations the foreign keys are gone, so the known list is added; a link is kept once.
INSERT INTO rehearsal.catalog_links (n, name, source_table, source_columns, ref_table, ref_columns)
SELECT 1000 + row_number() OVER (), k.name, k.source_table, k.source_columns, k.ref_table, k.ref_columns
FROM (VALUES
  ('known: course preference lesson', 'student_course_preferences', '{LessonId}'::text[], 'study_catalog_lessons', '{Id}'::text[]),
  ('known: learning context version', 'student_learning_contexts', '{CurriculumVersionId}', 'curriculum_versions', '{Id}'),
  ('known: learning context exam session', 'student_learning_contexts', '{TargetExamSessionId}', 'study_catalog_exam_sessions', '{Id}'),
  ('known: topic state topic', 'student_topic_states', '{TopicId}', 'study_catalog_topics', '{Id}'),
  ('known: plan task topic', 'study_plan_tasks', '{TopicId}', 'study_catalog_topics', '{Id}'),
  ('known: plan task outcome estimate', 'study_plan_task_outcomes', '{EstimateId,OutcomeId}', 'outcome_duration_estimates', '{Id,OutcomeId}'),
  ('known: goal school', 'academic_goals', '{target_school_id}', 'target_catalog', '{Id}'),
  ('known: goal program', 'academic_goals', '{target_university_program_id}', 'target_catalog', '{Id}')
) AS k(name, source_table, source_columns, ref_table, ref_columns)
WHERE k.ref_table IN (SELECT name FROM rehearsal.moved_tables)
  AND NOT EXISTS (SELECT 1 FROM unnest(k.source_columns) c WHERE NOT EXISTS (SELECT 1 FROM information_schema.columns i
    WHERE i.table_schema = 'coaching' AND i.table_name = k.source_table AND i.column_name = c))
  AND NOT EXISTS (SELECT 1 FROM rehearsal.catalog_links l WHERE l.source_table = k.source_table AND l.source_columns = k.source_columns);

-- Filled by keys.sql after the transfers: the keys the curriculum database holds for each referenced catalog table.
CREATE TABLE rehearsal.curriculum_keys (ref_table text NOT NULL, ref_columns text[] NOT NULL, key text NOT NULL);

SELECT 'moved tables: ' || count(*) || ', rows: ' || coalesce(sum(rows_before), 0) FROM rehearsal.moved_tables;
SELECT 'student links to the catalog: ' || count(*) FROM rehearsal.catalog_links;
