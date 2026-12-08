import test from 'node:test';
import assert from 'node:assert/strict';
import { existsSync, readFileSync, mkdtempSync, mkdirSync, rmSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join, dirname } from 'node:path';
import { spawnSync } from 'node:child_process';

// ADR-003, step 3 (shadow mode): Koçluk compared its copy of the curriculum with the curriculum service's snapshot. Since B4a
// Koçluk keeps no copy: the comparison is gone, the curriculum service still serves its snapshot (the import pack's checks).
const repo = new URL('../../', import.meta.url);
const read = path => readFileSync(new URL(path, repo), 'utf8');

const generated = [
  'services/curriculum-service/Curriculum.Infrastructure/CurriculumSnapshotSql.cs',
];

test('the snapshot query and the import pack are generated from one table list and are current', () => {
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

test('Koçluk no longer compares a copy: the shadow worker, reader, client and admin endpoint are gone (ADR-003 B4a)', () => {
  for (const path of ['services/coaching-service/Coaching.Infrastructure/Catalogs/CoachingCurriculumCopyReader.cs',
    'services/coaching-service/Coaching.Infrastructure/Catalogs/CurriculumShadowProcessor.cs',
    'services/coaching-service/Coaching.Infrastructure/ExternalServices/CurriculumSnapshotClient.cs',
    'services/coaching-service/Coaching.API/Controllers/CoachingCurriculumShadowAdminController.cs',
    'services/coaching-service/Coaching.Application/CatalogAdministration/CurriculumShadowShape.cs'])
    assert.equal(existsSync(new URL(path, repo)), false, `${path} is removed.`);
  assert.doesNotMatch(read('services/coaching-service/Coaching.Infrastructure/DependencyInjection.cs'), /Curriculum:Shadow|CurriculumShadowWorker|ICurriculumSnapshotSource/);
});

test('the curriculum overlay points Koçluk at the service; shadow mode is gone', () => {
  const overlay = read('docker-compose.curriculum.yml');
  assert.match(overlay, /\n  coaching-service:\n    environment:\n      - Services__CurriculumService=http:\/\/curriculum-service:8080\n/);
  for (const file of ['docker-compose.curriculum.yml', 'docker-compose.yml', 'docker-compose.production.yml'])
    assert.doesNotMatch(read(file), /Curriculum__Shadow/, file);
  for (const file of ['docker-compose.yml', 'docker-compose.production.yml'])
    assert.doesNotMatch(read(file), /CurriculumService/, `${file}: the curriculum service runs only with the curriculum overlay.`);
  const ci = read('.github/workflows/ci.yml');
  assert.match(ci, /node --test tests\/E2E\/curriculum-shadow\.contract\.test\.mjs/);
});
