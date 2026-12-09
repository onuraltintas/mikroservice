-- ADR-003 rehearsal, step 5 (Koçluk database, AFTER `--migrate-to 20261208100000_GoalTargetsWithoutCatalogLinks`):
-- the rollback in docs/CURRICULUM_CUTOVER_RUNBOOK.md brings every moved table back to coaching unchanged. Counts only.
\set ON_ERROR_STOP on
SET client_min_messages = warning;
CREATE TEMP TABLE results (check_name text, ok boolean, detail text);
DO $$ DECLARE t record; n bigint; BEGIN
  FOR t IN SELECT name, rows_before FROM rehearsal.moved_tables ORDER BY name LOOP
    IF to_regclass(format('coaching.%I', t.name)) IS NULL THEN
      INSERT INTO results VALUES ('back ' || t.name, false, 'not back in coaching');
    ELSE
      EXECUTE format('SELECT count(*) FROM coaching.%I', t.name) INTO n;
      INSERT INTO results VALUES ('back ' || t.name, n = t.rows_before, n || ' of ' || t.rows_before || ' rows');
    END IF;
  END LOOP; END $$;
INSERT INTO results SELECT 'backup schema empty', count(*) = 0, count(*) || ' tables left in coaching_curriculum_backup'
FROM pg_tables WHERE schemaname = 'coaching_curriculum_backup';
SELECT CASE WHEN ok THEN 'OK   ' ELSE 'FAIL ' END || check_name || ': ' || detail FROM results ORDER BY ok, check_name;
SELECT CASE WHEN bool_and(ok) THEN 'ROLLBACK PASSED' ELSE 'ROLLBACK FAILED: ' || count(*) FILTER (WHERE NOT ok) || ' check(s)' END FROM results;
