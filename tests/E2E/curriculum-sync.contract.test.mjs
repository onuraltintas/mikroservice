import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync, mkdtempSync, mkdirSync, rmSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join, dirname } from 'node:path';
import { spawnSync } from 'node:child_process';

// ADR-003, step 4a (change feed): the curriculum service records each edit as one change set; Koçluk applies them to its
// copy in order. The PostgreSQL rehearsal of the queries is tests/E2E/curriculum-import.postgres.test.mjs.
const repo = new URL('../../', import.meta.url);
const read = path => readFileSync(new URL(path, repo), 'utf8');
const generated = [
  'services/curriculum-service/Curriculum.Infrastructure/CurriculumChangeSql.cs',
  'services/coaching-service/Coaching.Infrastructure/Catalogs/CurriculumApplySql.cs',
  'services/curriculum-service/Curriculum.Infrastructure/CurriculumChangeFunctionSql.cs',
];

test('the change-feed queries are generated from the shared table list and are current', () => {
  const out = mkdtempSync(join(tmpdir(), 'curriculum-sync-gen-'));
  try {
    for (const path of generated) mkdirSync(join(out, dirname(path)), { recursive: true });
    const result = spawnSync('python3', [new URL('tools/curriculum/curriculum_sync_gen.py', repo).pathname, out], { encoding: 'utf8' });
    assert.equal(result.status, 0, result.stderr);
    for (const path of generated) assert.equal(read(path), readFileSync(join(out, path), 'utf8'), `${path}: rerun curriculum_sync_gen.py`);
  } finally {
    rmSync(out, { recursive: true, force: true });
  }
});

test('the curriculum service records change sets in the edit\'s transaction, one at a time, and deletes only link rows', () => {
  const recorder = read('services/curriculum-service/Curriculum.Infrastructure/CurriculumChangeRecorder.cs');
  assert.match(recorder, /CurrentTransaction is null\)\s*\n\s*throw new InvalidOperationException/);
  assert.match(recorder, /LOCK TABLE curriculum\.change_sets IN SHARE ROW EXCLUSIVE MODE/, 'Sequences become visible in order.');
  assert.match(recorder, /\["format"\] = CurriculumChangeSql\.Format,\s*\n\s*\["kind"\] = "changes"/);
  const sql = read(generated[0]);
  const deletable = [...sql.matchAll(/new\("(\w+)", \[[^\]]*\], true,/g)].map(m => m[1]);
  assert.deepEqual(deletable, ['outcomeSources', 'yksScopes', 'editionLessonBindings', 'examSessions'], 'A topic–outcome link is rejected, never deleted.');
  assert.match(read('services/curriculum-service/Curriculum.API/Program.cs'), /AddScoped<CurriculumChangeRecorder>\(\)/);
});

test('Koçluk applies the feed only when turned on and started, in order, under one lock, never touching its own columns', () => {
  const processor = read('services/coaching-service/Coaching.Infrastructure/Catalogs/CurriculumSyncProcessor.cs');
  assert.match(processor, /pg_advisory_xact_lock/);
  assert.match(processor, /CurriculumShadowOutcomes\.Match/);
  assert.match(processor, /CurriculumApplyStatement\.Build\(upserts, deletes\)/, 'A change set is one statement (composite keys).');
  const statement = read('services/coaching-service/Coaching.Infrastructure/Catalogs/CurriculumApplyStatement.cs');
  assert.match(statement, /parts\.Add\(\$"d_\{i\} AS/);
  assert.match(statement, /if \(list\.Prepare is not null\) parts\.Add/, 'Study records keep an outcome\'s old text.');
  const apply = read(generated[1]);
  assert.doesNotMatch(apply, /"ParentOutcomeId"/, 'Koçluk has no micro outcomes.');
  assert.doesNotMatch(apply, /DELETE FROM coaching\.(study_catalog_topics|study_catalog_lessons|study_catalog_units|study_catalog_outcomes|study_catalog_exams|study_catalog_topic_outcomes)\b/);

  const di = read('services/coaching-service/Coaching.Infrastructure/DependencyInjection.cs');
  assert.match(di, /if \(configuration\.GetValue\("Curriculum:Sync:Enabled", false\)\)\s*\n\s*services\.AddHostedService<Coaching\.Infrastructure\.Catalogs\.CurriculumSyncWorker>\(\);/);
  const client = read('services/coaching-service/Coaching.Infrastructure/ExternalServices/CurriculumChangeFeedClient.cs');
  assert.match(client, /\/internal\/curriculum\/v1\/change-sets\?after=\{afterSequence\}&limit=100/);
  assert.match(client, /InternalServiceAuthentication\.HeaderName/);

  const controller = read('services/coaching-service/Coaching.API/Controllers/CoachingCurriculumSyncAdminController.cs');
  assert.match(controller, /\[HasPermission\(PlatformPermissions\.Coaching\.ContentManage\)\]/);
  assert.match(controller, /\[MfaCategory\(MfaOperationCategories\.Coaching\)\]/);
  assert.match(controller, /\[Route\("api\/coaching-admin\/curriculum-sync"\)\]/);

  const migration = read('services/coaching-service/Coaching.Infrastructure/Data/Migrations/20261207150000_CurriculumSyncLog.cs');
  assert.match(migration, /name: "curriculum_sync_log"/);
  assert.doesNotMatch(migration, /study_catalog|curriculum_versions|official_curriculum/);

  assert.match(read('docker-compose.curriculum.yml'), /- Curriculum__Sync__Enabled=\$\{CURRICULUM_SYNC_ENABLED:-false\}/);
  for (const file of ['docker-compose.yml', 'docker-compose.production.yml']) assert.doesNotMatch(read(file), /Curriculum__Sync/);
  assert.match(read('.github/workflows/ci.yml'), /node --test tests\/E2E\/curriculum-sync\.contract\.test\.mjs/);
});

test('content packs have the same recorder as a database function, created by a curriculum migration', () => {
  const migration = read('services/curriculum-service/Curriculum.Infrastructure/Migrations/20261207160000_ChangeSetFunction.cs');
  assert.match(migration, /migrationBuilder\.Sql\(CurriculumChangeFunctionSql\.Create\)/);
  assert.match(migration, /migrationBuilder\.Sql\(CurriculumChangeFunctionSql\.Drop\)/);
  const fn = read(generated[2]);
  assert.match(fn, /LOCK TABLE curriculum\.change_sets IN SHARE ROW EXCLUSIVE MODE;/);
  assert.match(fn, /k NOT IN \('outcomeSources', 'yksScopes', 'editionLessonBindings', 'examSessions'\)/, 'Packs delete link rows and exam sessions only, never topic–outcome links.');
});

