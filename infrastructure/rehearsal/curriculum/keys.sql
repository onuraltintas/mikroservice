-- ADR-003 rehearsal, step 3 (Koçluk database, read only): writes the COPY statements that read, from the curriculum database,
-- the keys behind each catalog link captured in step 1. Its output is run with psql on the curriculum database and the
-- result is loaded into rehearsal.curriculum_keys. A link to a table the curriculum does not hold gives no statement, so
-- step 4 reports it as a failure.
\set ON_ERROR_STOP on
WITH wanted AS (
  SELECT DISTINCT ref_table, ref_columns FROM rehearsal.catalog_links
  UNION SELECT 'study_catalog_lessons', '{Id}'::text[]   -- exam results keep lesson and topic ids in JSON
  UNION SELECT 'study_catalog_topics', '{Id}'::text[])
SELECT format('COPY (SELECT %L, %L, concat_ws(''|'', %s) FROM %s) TO STDOUT;',
  w.ref_table, w.ref_columns::text,
  array_to_string(array(SELECT format('k.%I::text', c) FROM unnest(w.ref_columns) c), ', '),
  CASE WHEN m.curriculum_table = 'target_schools+target_programs'
    THEN '(SELECT "Id" FROM curriculum.target_schools UNION ALL SELECT "Id" FROM curriculum.target_programs) k'
    ELSE format('curriculum.%I k', m.curriculum_table) END)
FROM wanted w JOIN rehearsal.moved_tables m ON m.name = w.ref_table
WHERE m.curriculum_table IS NOT NULL
ORDER BY 1;
