-- ADR-003 rehearsal, step 3b (Koçluk database, read only): writes one statement per moved table that compares its row count
-- in Koçluk (taken in step 1) with the curriculum database. Run its output on the curriculum database. Fewer rows in the
-- curriculum is a failure; more is reported (rows the curriculum service seeds itself).
\set ON_ERROR_STOP on
SELECT format('SELECT CASE WHEN n = %s THEN ''OK   '' WHEN n > %s THEN ''MORE '' ELSE ''FAIL '' END || %L || n || '' of '' || %s FROM (SELECT count(*) AS n FROM %s) c;',
  rows_before, rows_before, format('curriculum %s <- %s: ', curriculum_table, name), rows_before,
  CASE WHEN curriculum_table = 'target_schools+target_programs'
    THEN '(SELECT "Id" FROM curriculum.target_schools UNION ALL SELECT "Id" FROM curriculum.target_programs) k'
    ELSE format('curriculum.%I', curriculum_table) END)
FROM rehearsal.moved_tables WHERE curriculum_table IS NOT NULL ORDER BY name;
