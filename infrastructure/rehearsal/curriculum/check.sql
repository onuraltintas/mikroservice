-- ADR-003 rehearsal, step 4 (Koçluk database, AFTER its new migrations and after the curriculum keys were loaded into
-- rehearsal.curriculum_keys(ref_table, ref_columns, key)): prints one line per check and a final verdict. Counts only.
\set ON_ERROR_STOP on
SET client_min_messages = warning;
CREATE TEMP TABLE results (check_name text, ok boolean, detail text);

-- 1. Every moved table is in the backup schema with all its rows, and gone from coaching.
DO $$ DECLARE t record; n bigint; BEGIN
  FOR t IN SELECT name, rows_before FROM rehearsal.moved_tables ORDER BY name LOOP
    IF to_regclass(format('coaching_curriculum_backup.%I', t.name)) IS NULL THEN
      INSERT INTO results VALUES ('backup ' || t.name, false, 'missing from coaching_curriculum_backup');
    ELSE
      EXECUTE format('SELECT count(*) FROM coaching_curriculum_backup.%I', t.name) INTO n;
      INSERT INTO results VALUES ('backup ' || t.name, n = t.rows_before, n || ' of ' || t.rows_before || ' rows');
    END IF;
    IF to_regclass(format('coaching.%I', t.name)) IS NOT NULL THEN
      INSERT INTO results VALUES ('gone ' || t.name, false, 'still in coaching');
    END IF;
  END LOOP; END $$;

-- 2. Nothing left in coaching points at the backup schema (no foreign key, trigger or function).
INSERT INTO results
SELECT 'no links into backup', count(*) = 0, count(*) || ' foreign keys from coaching into the backup schema'
FROM pg_constraint c JOIN pg_class s ON s.oid = c.conrelid JOIN pg_namespace sn ON sn.oid = s.relnamespace
JOIN pg_class r ON r.oid = c.confrelid JOIN pg_namespace rn ON rn.oid = r.relnamespace
WHERE c.contype = 'f' AND sn.nspname = 'coaching' AND rn.nspname = 'coaching_curriculum_backup';
INSERT INTO results
SELECT 'no functions on old tables', count(*) = 0, count(*) || ' coaching functions mentioning study_catalog_'
FROM pg_proc p JOIN pg_namespace n ON n.oid = p.pronamespace WHERE n.nspname = 'coaching' AND p.prosrc LIKE '%study_catalog_%';

-- 3. Every id the student data held through a foreign key exists in the curriculum database.
DO $$ DECLARE l record; total bigint; missing bigint; keys bigint; src text; BEGIN
  FOR l IN SELECT * FROM rehearsal.catalog_links ORDER BY n LOOP
    src := array_to_string(array(SELECT format('s.%I::text', c) FROM unnest(l.source_columns) c), ', ');
    SELECT count(*) INTO keys FROM rehearsal.curriculum_keys k WHERE k.ref_table = l.ref_table AND k.ref_columns = l.ref_columns;
    EXECUTE format('SELECT count(*), count(*) FILTER (WHERE NOT EXISTS (SELECT 1 FROM rehearsal.curriculum_keys k WHERE k.ref_table = %L AND k.ref_columns = %L AND k.key = concat_ws(''|'', %s))) FROM coaching.%I s WHERE %s',
      l.ref_table, l.ref_columns, src, l.source_table,
      array_to_string(array(SELECT format('s.%I IS NOT NULL', c) FROM unnest(l.source_columns) c), ' AND '))
      INTO total, missing;
    INSERT INTO results VALUES (format('ids %s.%s -> %s', l.source_table, array_to_string(l.source_columns, ','), l.ref_table),
      missing = 0 AND (keys > 0 OR total = 0), format('%s rows, %s not found in curriculum (%s curriculum keys)', total, missing, keys));
  END LOOP; END $$;

-- 4. Exam results keep lesson and topic ids inside JSON (no foreign key): those must be found too.
DO $$ DECLARE total bigint; missing bigint; BEGIN
  IF to_regclass('coaching.exam_results') IS NOT NULL THEN
    WITH ids AS (
      SELECT lower(COALESCE(item->>'LessonId', item->>'lessonId')) AS lesson, lower(COALESCE(item->>'TopicId', item->>'topicId')) AS topic
      FROM coaching.exam_results r CROSS JOIN LATERAL jsonb_array_elements(CASE WHEN jsonb_typeof(r.lesson_answers) = 'array' THEN r.lesson_answers ELSE '[]' END) item)
    SELECT count(*), count(*) FILTER (WHERE
        (lesson IS NOT NULL AND NOT EXISTS (SELECT 1 FROM rehearsal.curriculum_keys k WHERE k.ref_table = 'study_catalog_lessons' AND k.ref_columns = '{Id}' AND k.key = lesson))
     OR (topic IS NOT NULL AND NOT EXISTS (SELECT 1 FROM rehearsal.curriculum_keys k WHERE k.ref_table = 'study_catalog_topics' AND k.ref_columns = '{Id}' AND k.key = topic)))
    INTO total, missing FROM ids;
    INSERT INTO results VALUES ('exam result lesson/topic ids', missing = 0, total || ' answers, ' || missing || ' with an id not in curriculum');
  END IF; END $$;

SELECT CASE WHEN ok THEN 'OK   ' ELSE 'FAIL ' END || check_name || ': ' || detail FROM results ORDER BY ok, check_name;
SELECT CASE WHEN bool_and(ok) THEN 'REHEARSAL PASSED' ELSE 'REHEARSAL FAILED: ' || count(*) FILTER (WHERE NOT ok) || ' check(s)' END FROM results;
