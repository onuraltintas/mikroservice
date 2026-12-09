import { test, before, after } from 'node:test';
import assert from 'node:assert/strict';
import { spawnSync } from 'node:child_process';

// Runs the rehearsal SQL (infrastructure/rehearsal/curriculum) on a small Koçluk and curriculum pair, with the table moves
// of the B4c migrations simulated by hand:
//   CURRICULUM_REHEARSAL_TEST_DATABASE_URL=postgres://user:pass@127.0.0.1:5432/postgres \
//   node --test tests/E2E/curriculum-rehearsal.postgres.test.mjs
const serverUrl = process.env.CURRICULUM_REHEARSAL_TEST_DATABASE_URL;
const skip = !serverUrl && 'set CURRICULUM_REHEARSAL_TEST_DATABASE_URL';
const sqlDir = new URL('../../infrastructure/rehearsal/curriculum/', import.meta.url).pathname;
const url = name => { const u = new URL(serverUrl); u.pathname = `/${name}`; return u.toString(); };
const coaching = `rehearsal_coaching_${process.pid}`, curriculum = `rehearsal_curriculum_${process.pid}`;
const psql = (database, args, input) => {
  const result = spawnSync('psql', [url(database), '-X', '-q', '-At', '-v', 'ON_ERROR_STOP=1', ...args], { input, encoding: 'utf8' });
  assert.equal(result.status, 0, result.stderr);
  return result.stdout.trim();
};
const file = name => ['-f', sqlDir + name];
const id = n => `00000000-0000-4000-8000-${String(n).padStart(12, '0')}`;

before(() => {
  if (skip) return;
  psql('postgres', ['-c', `CREATE DATABASE ${coaching}`, '-c', `CREATE DATABASE ${curriculum}`]);
  psql(coaching, [], `CREATE SCHEMA coaching;
    CREATE TABLE coaching.study_catalog_lessons ("Id" uuid PRIMARY KEY);
    CREATE TABLE coaching.study_catalog_topics ("Id" uuid PRIMARY KEY, "LessonId" uuid REFERENCES coaching.study_catalog_lessons);
    CREATE TABLE coaching.outcome_duration_estimates ("Id" uuid, "OutcomeId" uuid, PRIMARY KEY ("Id", "OutcomeId"));
    CREATE TABLE coaching.target_catalog ("Id" uuid PRIMARY KEY);
    CREATE TABLE coaching.study_plan_tasks ("TopicId" uuid REFERENCES coaching.study_catalog_topics);
    CREATE TABLE coaching.study_plan_task_outcomes ("EstimateId" uuid, "OutcomeId" uuid,
      FOREIGN KEY ("EstimateId", "OutcomeId") REFERENCES coaching.outcome_duration_estimates);
    CREATE TABLE coaching.academic_goals (target_school_id uuid REFERENCES coaching.target_catalog, target_university_program_id uuid);
    CREATE TABLE coaching.exam_results (lesson_answers jsonb);
    INSERT INTO coaching.study_catalog_lessons VALUES ('${id(1)}');
    INSERT INTO coaching.study_catalog_topics VALUES ('${id(2)}', '${id(1)}'), ('${id(3)}', null);
    INSERT INTO coaching.outcome_duration_estimates VALUES ('${id(4)}', '${id(5)}');
    INSERT INTO coaching.target_catalog VALUES ('${id(6)}'), ('${id(7)}');
    INSERT INTO coaching.study_plan_tasks VALUES ('${id(2)}'), (null);
    INSERT INTO coaching.study_plan_task_outcomes VALUES ('${id(4)}', '${id(5)}');
    INSERT INTO coaching.academic_goals VALUES ('${id(6)}', '${id(7)}');
    INSERT INTO coaching.exam_results VALUES ('[{"LessonId":"${id(1).toUpperCase()}","topicId":"${id(2)}"}]'), ('{}');`);
  psql(curriculum, [], `CREATE SCHEMA curriculum;
    CREATE TABLE curriculum.lessons ("Id" uuid); CREATE TABLE curriculum.topics ("Id" uuid);
    CREATE TABLE curriculum.outcome_duration_estimates ("Id" uuid, "OutcomeId" uuid);
    CREATE TABLE curriculum.target_schools ("Id" uuid); CREATE TABLE curriculum.target_programs ("Id" uuid);
    INSERT INTO curriculum.lessons VALUES ('${id(1)}'); INSERT INTO curriculum.topics VALUES ('${id(2)}'), ('${id(3)}');
    INSERT INTO curriculum.outcome_duration_estimates VALUES ('${id(4)}', '${id(5)}');
    INSERT INTO curriculum.target_schools VALUES ('${id(6)}'); INSERT INTO curriculum.target_programs VALUES ('${id(7)}');`);
});
after(() => { if (!skip) psql('postgres', ['-c', `DROP DATABASE ${coaching}`, '-c', `DROP DATABASE ${curriculum}`]); });

const move = () => psql(coaching, [], `CREATE SCHEMA coaching_curriculum_backup;
  ALTER TABLE coaching.study_plan_tasks DROP CONSTRAINT "study_plan_tasks_TopicId_fkey";
  ALTER TABLE coaching.study_plan_task_outcomes DROP CONSTRAINT "study_plan_task_outcomes_EstimateId_OutcomeId_fkey";
  ALTER TABLE coaching.academic_goals DROP CONSTRAINT academic_goals_target_school_id_fkey;
  ${['study_catalog_topics', 'study_catalog_lessons', 'outcome_duration_estimates', 'target_catalog']
    .map(t => `ALTER TABLE coaching.${t} SET SCHEMA coaching_curriculum_backup;`).join('\n')}`);

test('capture, counts, keys, checks and rollback check work end to end', { skip }, () => {
  assert.deepEqual(psql(coaching, file('capture.sql')).split('\n'), ['moved tables: 4, rows: 6', 'student links to the catalog: 4']);
  const counts = psql(curriculum, [], psql(coaching, file('counts.sql')));
  assert.equal(counts.split('\n').filter(line => line.startsWith('OK ')).length, 4, counts);
  psql(coaching, ['-c', 'COPY rehearsal.curriculum_keys FROM STDIN'], psql(curriculum, [], psql(coaching, file('keys.sql'))) + '\n');
  move();
  assert.match(psql(coaching, file('check.sql')), /REHEARSAL PASSED$/);

  psql(coaching, ['-c', `INSERT INTO coaching.academic_goals VALUES ('${id(99)}', null)`]);
  const failed = psql(coaching, file('check.sql'));
  assert.match(failed, /FAIL ids academic_goals\.target_school_id -> target_catalog: 2 rows, 1 not found/);
  assert.match(failed, /REHEARSAL FAILED: 1 check\(s\)$/);

  assert.match(psql(coaching, file('rollback-check.sql')), /ROLLBACK FAILED: 5 check\(s\)$/, 'Tables still in the backup schema fail.');
  psql(coaching, [], ['study_catalog_topics', 'study_catalog_lessons', 'outcome_duration_estimates', 'target_catalog']
    .map(t => `ALTER TABLE coaching_curriculum_backup.${t} SET SCHEMA coaching;`).join('\n'));
  assert.match(psql(coaching, file('rollback-check.sql')), /ROLLBACK PASSED$/);
});
