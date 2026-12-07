import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync, mkdtempSync, mkdirSync, rmSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join, dirname } from 'node:path';
import { spawnSync } from 'node:child_process';

// ADR-003, step 3 (shadow mode): Koçluk compares its copy of the curriculum with the curriculum service's snapshot and
// only counts the differences. The PostgreSQL rehearsal of the queries is tests/E2E/curriculum-import.postgres.test.mjs.
const repo = new URL('../../', import.meta.url);
const read = path => readFileSync(new URL(path, repo), 'utf8');

const generated = [
  'services/curriculum-service/Curriculum.Infrastructure/CurriculumSnapshotSql.cs',
  'services/coaching-service/Coaching.Infrastructure/Catalogs/CurriculumShadowSql.cs',
  'services/coaching-service/Coaching.Application/CatalogAdministration/CurriculumShadowShape.cs',
];

test('the shadow queries and the import pack are generated from one table list and are current', () => {
  const out = mkdtempSync(join(tmpdir(), 'curriculum-shadow-gen-'));
  try {
    for (const path of generated) mkdirSync(join(out, dirname(path)), { recursive: true });
    mkdirSync(join(out, 'pack'));
    for (const [script, target] of [['curriculum_shadow_gen.py', out], ['curriculum_import_gen.py', join(out, 'pack')]]) {
      const result = spawnSync('python3', [new URL(`tools/curriculum/${script}`, repo).pathname, target], { encoding: 'utf8' });
      assert.equal(result.status, 0, result.stderr);
    }
    for (const path of generated) assert.equal(read(path), readFileSync(join(out, path), 'utf8'), `${path}: rerun curriculum_shadow_gen.py`);
    for (const name of ['export.sql', 'import.sql'])
      assert.equal(read(`content-packs/curriculum-import/v1/${name}`), readFileSync(join(out, 'pack', name), 'utf8'), `${name}: rerun curriculum_import_gen.py`);
  } finally {
    rmSync(out, { recursive: true, force: true });
  }
});

test('the curriculum service serves its snapshot to read copies with the service key, read-only, outside the gateway', () => {
  const endpoints = read('services/curriculum-service/Curriculum.API/CurriculumEndpoints.cs');
  assert.match(endpoints, /MapGet\(\$"\{InternalPrefix\}\/snapshot"[\s\S]*?InternalServiceAuthentication\.IsValid\(request, configuration\)[\s\S]*?\.AllowAnonymous\(\);/);
  const reader = read('services/curriculum-service/Curriculum.Infrastructure/CurriculumReader.cs');
  assert.match(reader, /CurriculumSnapshotSql\.Query/);
  assert.match(reader, /IsolationLevel\.RepeatableRead/);
  assert.match(reader, /SET TRANSACTION READ ONLY/);
  const gateway = read('services/api-gateway/appsettings.json');
  assert.doesNotMatch(gateway, /\/internal\/curriculum/);
});

test('Koçluk only reads its catalog in shadow mode and runs it only when a deployment turns it on', () => {
  const copy = read('services/coaching-service/Coaching.Infrastructure/Catalogs/CoachingCurriculumCopyReader.cs');
  assert.match(copy, /CurriculumShadowSql\.Query/);
  assert.match(copy, /IsolationLevel\.RepeatableRead/);
  assert.match(copy, /SET TRANSACTION READ ONLY/);
  const processor = read('services/coaching-service/Coaching.Infrastructure/Catalogs/CurriculumShadowProcessor.cs');
  assert.doesNotMatch(processor, /StudyCatalog|CurriculumVersion|OfficialCurriculum/, 'The processor writes only its own run records.');
  assert.match(processor, /CurriculumShadowComparer\.Compare/);

  const di = read('services/coaching-service/Coaching.Infrastructure/DependencyInjection.cs');
  assert.match(di, /if \(configuration\.GetValue\("Curriculum:Shadow:Enabled", false\)\)\s*\n\s*services\.AddHostedService<Coaching\.Infrastructure\.Catalogs\.CurriculumShadowWorker>\(\);/);
  assert.match(di, /AddHttpClient<Coaching\.Application\.CatalogAdministration\.ICurriculumSnapshotSource, Coaching\.Infrastructure\.ExternalServices\.CurriculumSnapshotClient>/);
  const client = read('services/coaching-service/Coaching.Infrastructure/ExternalServices/CurriculumSnapshotClient.cs');
  assert.match(client, /Services:CurriculumService"\] \?\? "http:\/\/localhost:5013"/);
  assert.match(client, /\/internal\/curriculum\/v1\/snapshot/);
  assert.match(client, /InternalServiceAuthentication\.HeaderName/);

  const controller = read('services/coaching-service/Coaching.API/Controllers/CoachingCurriculumShadowAdminController.cs');
  assert.match(controller, /\[HasPermission\(PlatformPermissions\.Coaching\.ContentManage\)\]/);
  assert.match(controller, /\[MfaCategory\(MfaOperationCategories\.Coaching\)\]/);
  assert.match(controller, /\[Route\("api\/coaching-admin\/curriculum-shadow"\)\]/);

  const migration = read('services/coaching-service/Coaching.Infrastructure/Data/Migrations/20261207140000_CurriculumShadowRuns.cs');
  assert.match(migration, /name: "curriculum_shadow_runs"/);
  assert.doesNotMatch(migration, /study_catalog|curriculum_versions|official_curriculum/, 'Shadow mode adds its own table only.');
});

test('the curriculum overlay points Koçluk at the service; shadow mode stays off unless asked for', () => {
  const overlay = read('docker-compose.curriculum.yml');
  assert.match(overlay, /\n  coaching-service:\n    environment:\n      - Services__CurriculumService=http:\/\/curriculum-service:8080\n      - Curriculum__Shadow__Enabled=\$\{CURRICULUM_SHADOW_ENABLED:-false\}/);
  for (const file of ['docker-compose.yml', 'docker-compose.production.yml'])
    assert.doesNotMatch(read(file), /Curriculum__Shadow|CurriculumService/, `${file}: shadow mode runs only with the curriculum overlay.`);
  const ci = read('.github/workflows/ci.yml');
  assert.match(ci, /node --test tests\/E2E\/curriculum-shadow\.contract\.test\.mjs/);
});
