import { test, before, after, beforeEach } from 'node:test';
import assert from 'node:assert/strict';
import { mkdtempSync, readFileSync, rmSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import path from 'node:path';
import { spawnSync } from 'node:child_process';
import { fileURLToPath } from 'node:url';

// Rehearses programs/v7 (weekly Kelime Çiftleri warm-up, decision 26.12.2026) on a disposable database of a local server:
//   PROGRAMS_V7_TEST_DATABASE_URL=postgres://user:pass@127.0.0.1:5432/postgres node --test tests/E2E/program-word-pairs-v7.postgres.test.mjs
const serverUrl = process.env.PROGRAMS_V7_TEST_DATABASE_URL;
const skip = !serverUrl && 'set PROGRAMS_V7_TEST_DATABASE_URL to run against a local PostgreSQL server';
const pack = new URL('../../content-packs/programs/v7/', import.meta.url);
const plans = JSON.parse(readFileSync(new URL('programs.json', pack), 'utf8'));
const plan = plans.find(item => item.age === 'Child' && item.level === 3);
const database = `programs_v7_test_${process.pid}`;
const databaseUrl = () => { const url = new URL(serverUrl); url.pathname = `/${database}`; return url.toString(); };
const run = (url, input, success = true) => {
  const result = spawnSync('psql', [url, '-X', '-qAt', '-v', 'ON_ERROR_STOP=1'], { input, encoding: 'utf8', timeout: 120000 });
  if (success) assert.equal(result.status, 0, result.stderr || result.error?.message);
  return result;
};
const sql = (input, success = true) => run(databaseUrl(), input, success);
const packSql = name => sql(readFileSync(new URL(name, pack), 'utf8')).stdout;
const node = (script, ...args) => spawnSync(process.execPath, [fileURLToPath(new URL(script, pack)), ...args], { encoding: 'utf8' });
const uuid = (prefix, index) => `${prefix}-0000-0000-0000-${String(index).padStart(12, '0')}`;
const dayOf = slot => (slot.WeekNumber - 1) * 7 + slot.DayNumber;
const progressId = uuid('99999999', 1), studentId = uuid('88888888', 1);
let work;

before(() => {
  if (skip) return;
  run(serverUrl, `DROP DATABASE IF EXISTS ${database}; CREATE DATABASE ${database};`);
  work = mkdtempSync(path.join(tmpdir(), 'programs-v7-'));
});
after(() => {
  if (skip) return;
  run(serverUrl, `DROP DATABASE IF EXISTS ${database};`);
  rmSync(work, { recursive: true, force: true });
});

// One open Child/3 assignment on day 6: days 1–5 are logged, day 6 has a session but no log yet.
beforeEach(() => {
  if (skip) return;
  const types = [...new Set(plans.flatMap(item => [item.previousPattern, item.pattern]).flatMap(pattern => Object.entries(pattern)
    .filter(([key]) => key.startsWith('week')).flatMap(([, week]) => Object.values(week).flat().map(slot => slot.type))))];
  const ages = [...new Set(plans.map(item => item.ageId))];
  const exercises = types.flatMap(type => ages.flatMap(ageId => [1, 2, 3, 4, 5].flatMap(level =>
    (type === 'Comprehension' ? ['learning', 'evaluation'] : [null]).map(mode => ({ type, ageId, level, mode })))))
    .map((item, index) => ({ ...item, id: uuid('20000000', index + 1) }));
  const schedule = Array.from({ length: 28 }, (_, index) => index).flatMap(index => plan.previousPattern[`week${Math.floor(index / 7) + 1}`][`day${index % 7 + 1}`]
    .map((slot, position) => ({ WeekNumber: Math.floor(index / 7) + 1, DayNumber: index % 7 + 1, Order: position + 1,
      ExerciseId: exercises.find(item => item.type === slot.type && item.ageId === plan.ageId && item.level === 3
        && (!slot.comprehensionMode || item.mode === slot.comprehensionMode)).id })));
  sql(`DROP SCHEMA IF EXISTS speed_reading CASCADE; CREATE SCHEMA speed_reading;
    CREATE TABLE speed_reading.exercise_types(id uuid PRIMARY KEY,name text,is_active boolean DEFAULT true,is_deleted boolean DEFAULT false);
    INSERT INTO speed_reading.exercise_types(id,name) VALUES ${types.map((name, index) => `('${uuid('30000000', index + 1)}','${name}')`).join(',')};
    CREATE TABLE speed_reading.exercises(id uuid PRIMARY KEY,exercise_type_id uuid,target_age_group_id uuid,difficulty_level int,
      configuration_json jsonb,is_active boolean DEFAULT true,is_deleted boolean DEFAULT false,is_assessment_only boolean DEFAULT false);
    INSERT INTO speed_reading.exercises(id,exercise_type_id,target_age_group_id,difficulty_level,configuration_json) VALUES ${exercises.map(item =>
    `('${item.id}','${uuid('30000000', types.indexOf(item.type) + 1)}','${item.ageId}',${item.level},'${JSON.stringify(item.mode ? { engineConfig: { comprehensionMode: item.mode } } : {})}')`).join(',')};
    CREATE TABLE speed_reading.program_templates(id uuid PRIMARY KEY,"TargetAgeGroupConfigurationId" uuid,"InitialDifficultyLevel" int,
      "WeeklyPatternJson" jsonb,"Description" varchar(4000),"IsActive" boolean DEFAULT true,"IsDeleted" boolean DEFAULT false,"IsAssessment" boolean DEFAULT false,
      "TotalDays" int DEFAULT 28,"TotalWeeks" int DEFAULT 4,version int DEFAULT 4,updated_at timestamptz DEFAULT '2026-10-31T00:00:00Z',
      updated_by text DEFAULT 'system:program-blocks-v6');
    INSERT INTO speed_reading.program_templates(id,"TargetAgeGroupConfigurationId","InitialDifficultyLevel","WeeklyPatternJson","Description") VALUES ${plans.map(item =>
    `('${item.id}','${item.ageId}',${item.level},$p$${JSON.stringify(item.previousPattern)}$p$::jsonb,$d$${item.description}$d$)`).join(',')};
    CREATE TABLE speed_reading.student_program_progress(id uuid PRIMARY KEY,"UserId" uuid,"ProgramTemplateId" uuid,"AssignedDate" timestamptz,
      "ScheduleJson" jsonb,"CurrentWeek" int,"CurrentDay" int,"DaysCompleted" int,"ExercisesCompleted" int,"IsActive" boolean DEFAULT true,
      "CompletedDate" timestamptz,version int DEFAULT 2,updated_at timestamptz DEFAULT '2026-12-20T00:00:00Z',updated_by text DEFAULT 'student');
    CREATE TABLE speed_reading.daily_exercise_logs(id uuid PRIMARY KEY,"StudentProgramProgressId" uuid,"WeekNumber" int,"DayNumber" int,"ExerciseId" uuid);
    CREATE TABLE speed_reading.exercise_sessions(id uuid PRIMARY KEY,student_id uuid,assessment_attempt_id uuid,start_time timestamptz);
    INSERT INTO speed_reading.student_program_progress VALUES('${progressId}','${studentId}','${plan.id}','2026-12-14T00:00:00Z',$s$${JSON.stringify(schedule)}$s$,1,6,5,30,true);
    INSERT INTO speed_reading.daily_exercise_logs SELECT gen_random_uuid(),'${progressId}',1,day,'${exercises[0].id}' FROM generate_series(1,5) day;
    INSERT INTO speed_reading.exercise_sessions VALUES('${uuid('66666666', 1)}','${studentId}',NULL,'2026-12-20T00:00:00Z');`);
});

const inventory = () => sql(`SELECT md5(string_agg(md5(t::text),'' ORDER BY t::text)) FROM (
  SELECT to_jsonb(p) t FROM speed_reading.program_templates p UNION ALL SELECT to_jsonb(s) FROM speed_reading.student_program_progress s
  UNION ALL SELECT to_jsonb(l) FROM speed_reading.daily_exercise_logs l UNION ALL SELECT to_jsonb(e) FROM speed_reading.exercise_sessions e) rows;`).stdout;
const prepare = () => {
  writeFileSync(path.join(work, 'snapshot.json'), packSql('snapshot.sql'));
  return node('prepare-release.mjs', path.join(work, 'snapshot.json'), path.join(work, 'release'));
};
const release = (name, success = true) => sql(readFileSync(path.join(work, 'release', name), 'utf8'), success);
const activity = () => sql(`INSERT INTO speed_reading.daily_exercise_logs SELECT gen_random_uuid(),'${progressId}',1,6,id FROM speed_reading.exercises LIMIT 1;`);

test('applies, verifies, is idempotent and rolls back exactly', { skip }, () => {
  const original = inventory();
  const prepared = prepare();
  assert.equal(prepared.status, 0, prepared.stderr);
  const protectedBefore = release('inventory-protected.sql').stdout;
  release('apply.sql');
  assert.match(packSql('verify.sql'), /PASS/);
  assert.equal(release('inventory-protected.sql').stdout, protectedBefore);
  writeFileSync(path.join(work, 'after.json'), packSql('snapshot.sql'));
  // The release directory is a flat copy, so its own files must be enough.
  const verified = spawnSync(process.execPath, [path.join(work, 'release', 'verify-release.mjs'), path.join(work, 'snapshot.json'), path.join(work, 'after.json')], { encoding: 'utf8' });
  assert.equal(verified.status, 0, verified.stderr);
  assert.match(packSql('inventory.sql'), /"wordPairsSlots": 4/);
  const first = inventory();
  assert.notEqual(first, original);
  release('apply.sql');
  assert.equal(inventory(), first);
  release('rollback.sql');
  assert.equal(inventory(), original);
});

test('keeps a started day 6 and changes only the warm-up of days 13, 18 and 25', { skip }, () => {
  const read = () => JSON.parse(sql('SELECT "ScheduleJson" FROM speed_reading.student_program_progress;').stdout);
  const types = new Map(sql(`SELECT e.id||'|'||t.name||'|'||e.difficulty_level FROM speed_reading.exercises e JOIN speed_reading.exercise_types t ON t.id=e.exercise_type_id;`)
    .stdout.trim().split(/\r?\n/).map(row => row.split('|')).map(([id, ...rest]) => [id, rest.join('/')]));
  const ages = new Map(sql('SELECT id||$$|$$||target_age_group_id FROM speed_reading.exercises;').stdout.trim().split(/\r?\n/).map(row => row.split('|')));
  // Day 18 was adapted one level up.
  const [up] = [...types].find(([id, name]) => name === 'TargetHunt/4' && ages.get(id) === plan.ageId);
  const index = read().findIndex(slot => dayOf(slot) === 18 && slot.Order === 1);
  sql(`UPDATE speed_reading.student_program_progress SET "ScheduleJson"=jsonb_set("ScheduleJson",'{${index},ExerciseId}','"${up}"');`);
  const before = read();
  const prepared = prepare();
  assert.equal(prepared.status, 0, prepared.stderr);
  release('apply.sql');
  const changed = read().filter((slot, index) => slot.ExerciseId !== before[index].ExerciseId);
  assert.deepEqual(changed.map(slot => [dayOf(slot), slot.Order, types.get(slot.ExerciseId)]), [[13, 1, 'WordPairs/3'], [18, 1, 'WordPairs/4'], [25, 1, 'WordPairs/3']]);
});

test('stops when training activity changed after the snapshot', { skip }, () => {
  assert.equal(prepare().status, 0);
  activity();
  const current = inventory();
  const failed = release('apply.sql', false);
  assert.notEqual(failed.status, 0); assert.match(failed.stderr, /fresh snapshot/);
  assert.equal(inventory(), current);
});

test('stops when only a new session exists', { skip }, () => {
  assert.equal(prepare().status, 0);
  sql(`INSERT INTO speed_reading.exercise_sessions VALUES('${uuid('66666666', 2)}','${studentId}',NULL,'2026-12-21T00:00:00Z');`);
  const failed = release('apply.sql', false);
  assert.notEqual(failed.status, 0); assert.match(failed.stderr, /fresh snapshot/);
});

test('rollback refuses after new activity', { skip }, () => {
  assert.equal(prepare().status, 0);
  release('apply.sql');
  activity();
  const current = inventory();
  const failed = release('rollback.sql', false);
  assert.notEqual(failed.status, 0); assert.match(failed.stderr, /fresh snapshot/);
  assert.equal(inventory(), current);
});

test('preparation stops when a live pattern or description differs from v6', { skip }, () => {
  sql(`UPDATE speed_reading.program_templates SET "WeeklyPatternJson"=jsonb_set("WeeklyPatternJson",'{week2,day1,0,type}','"Saccade"') WHERE id='${plan.id}';`);
  const pattern = prepare();
  assert.notEqual(pattern.status, 0); assert.match(pattern.stderr, /Live pattern changed/);
  sql(`UPDATE speed_reading.program_templates SET "WeeklyPatternJson"=$p$${JSON.stringify(plan.previousPattern)}$p$::jsonb,"Description"='Elle düzenlendi' WHERE id='${plan.id}';`);
  const description = prepare();
  assert.notEqual(description.status, 0); assert.match(description.stderr, /Live description changed/);
});
