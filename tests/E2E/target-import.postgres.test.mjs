import { test, before, after } from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync, writeFileSync, mkdtempSync, rmSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import { spawnSync } from 'node:child_process';

// Rehearses content-packs/target-import/v1 (ADR-003 B2) on a disposable database holding Koçluk's target tables and the
// curriculum schema side by side:
//   CURRICULUM_IMPORT_TEST_DATABASE_URL=postgres://user:pass@127.0.0.1:5432/postgres node --test tests/E2E/target-import.postgres.test.mjs
const serverUrl = process.env.CURRICULUM_IMPORT_TEST_DATABASE_URL;
const skip = !serverUrl && 'set CURRICULUM_IMPORT_TEST_DATABASE_URL';
const file = path => readFileSync(new URL(`../../${path}`, import.meta.url), 'utf8');
const database = `target_import_test_${process.pid}`;
const databaseUrl = () => { const url = new URL(serverUrl); url.pathname = `/${database}`; return url.toString(); };
const psql = (args, input, url = databaseUrl()) => spawnSync('psql', [url, '-X', '-v', 'ON_ERROR_STOP=1', ...args],
  { input, encoding: 'utf8', timeout: 300000, maxBuffer: 64 * 1024 * 1024 });
const run = (sql, url) => {
  const result = psql(['-qAt'], sql, url);
  assert.equal(result.status, 0, result.stderr || result.error?.message);
  return result.stdout.trim();
};

let work;
const exportTargets = () => {
  const result = spawnSync('psql', [databaseUrl(), '-X', '-qAt', '-v', 'ON_ERROR_STOP=1', '-f', join(work, 'export.sql')],
    { encoding: 'utf8', env: { ...process.env, PGOPTIONS: '-c default_transaction_read_only=on' }, maxBuffer: 64 * 1024 * 1024 });
  assert.equal(result.status, 0, result.stderr);
  writeFileSync(join(work, 'targets.json'), result.stdout);
  return JSON.parse(result.stdout);
};
const importTargets = () => psql(['-qAt', '-f', join(work, 'import.sql')], readFileSync(join(work, 'targets.json'), 'utf8'));
const id = n => `00000000-0000-4000-8000-${String(n).padStart(12, '0')}`;

const seed = `
INSERT INTO coaching.target_catalog ("Id","CatalogType","Source","SourceId","Name","City","District","ScoreType","IsActive","MinimumScore",
  "Rank","Percentile","PlacementYear","UpdatedAt","InstitutionName","ProgramCode","FacultyName","Degree","Quota","SourceUrl")
VALUES ('${id(1)}','UniversityProgram','mebi-yks','101110','Bilgisayar Mühendisliği','ANKARA',null,'SAY',true,512.34567,
  1200,0.5,2025,'2026-11-01 10:00:00+03','ORTA DOĞU TEKNİK ÜNİVERSİTESİ','101110','Mühendislik Fakültesi','Bachelor',120,'https://yokatlas.yok.gov.tr'),
  ('${id(2)}','UniversityProgram','mebi-yks','101111','Ergoterapi (KKTC Uyruklu)','ANKARA',null,'SAY',true,null,null,null,null,null,
  'HACETTEPE ÜNİVERSİTESİ','101111',null,'Bachelor',null,null);
INSERT INTO coaching.target_catalog ("Id","CatalogType","Source","SourceId","Name","City","District","ScoreType","IsActive","MinimumScore",
  "PlacementYear","ProvinceId","DistrictId","InstitutionType","Language")
VALUES ('${id(3)}','School','meb-lgs','964571','Ankara Fen Lisesi','ANKARA','ÇANKAYA','LGS',true,490.12,2025,'06','0601','Fen Lisesi','İngilizce');
INSERT INTO coaching.score_models VALUES ('${id(4)}',2025,'LGS',200,0,
  '[{"Exam":"LGS","Section":"TUR","Coefficient":4}]','[{"Score":500,"Rank":1,"Percentile":0.01},{"Score":400,"Rank":80000,"Percentile":8}]',
  0.2,30,'${id(9)}','2026-11-01 07:00:00+00','2026-11-01 07:00:00+00',null,null,null);
INSERT INTO coaching.score_model_versions VALUES ('${id(5)}','${id(6)}',2025,'LGS','Upload',200,0,'[]','[]',0.2,30,2,repeat('b',64),'İlk yükleme',
  '${id(9)}','2026-11-01 07:00:00+00',null);
`;

before(() => {
  if (skip) return;
  work = mkdtempSync(join(tmpdir(), 'target-import-'));
  for (const name of ['export.sql', 'import.sql']) writeFileSync(join(work, name), file(`content-packs/target-import/v1/${name}`));
  run(`DROP DATABASE IF EXISTS ${database}; CREATE DATABASE ${database};`, serverUrl);
  run(file('tests/E2E/fixtures/curriculum-import/coaching-catalog-schema.sql'));
  run(file('tests/E2E/fixtures/curriculum-import/curriculum-schema.sql'));
  run(seed);
});

after(() => {
  if (skip) return;
  run(`DROP DATABASE IF EXISTS ${database};`, serverUrl);
  rmSync(work, { recursive: true, force: true });
});

test('the export carries programmes, schools, score models and versions with Koçluk ids and curriculum column names', { skip }, () => {
  const doc = exportTargets();
  assert.equal(doc.format, 'target-import/v1');
  assert.deepEqual(doc.programs.map(x => x.Id), [id(1), id(2)]);
  assert.equal(doc.programs[0].UniversityName, 'ORTA DOĞU TEKNİK ÜNİVERSİTESİ');
  assert.equal(doc.programs[0].ProgramType, 'Bachelor');
  assert.equal(doc.programs[0].ScoreYear, 2025);
  assert.equal(doc.schools[0].ProvinceId, '06');
  assert.equal(doc.scoreModels[0].CoefficientsJson[0].Section, 'TUR');
  assert.equal(doc.scoreModelVersions.length, 1);
});

test('the import inserts every row unchanged, and a second run changes nothing', { skip }, () => {
  const first = importTargets();
  assert.equal(first.status, 0, first.stderr);
  assert.match(first.stdout, /programs: 2 exported, 2 inserted, 0 updated/);
  assert.match(first.stdout, /scoreModels: 1 exported, 1 inserted, 0 updated/);
  assert.equal(run(`SELECT "MinimumScore"::text || ' ' || "UniversityName" FROM curriculum.target_programs WHERE "Id" = '${id(1)}'`),
    '512.34567 ORTA DOĞU TEKNİK ÜNİVERSİTESİ');
  assert.equal(run(`SELECT "RanksJson" -> 1 ->> 'Rank' FROM curriculum.score_models`), '80000');
  const second = importTargets();
  assert.equal(second.status, 0, second.stderr);
  assert.match(second.stdout, /programs: 2 exported, 0 inserted, 0 updated/);
  assert.match(second.stdout, /scoreModelVersions: 1 exported, 0 inserted, 0 updated/);
});

test('a changed Koçluk row updates in place; a row the curriculum rules refuse keeps nothing', { skip }, () => {
  run(`UPDATE coaching.target_catalog SET "MinimumScore" = 495.5 WHERE "Id" = '${id(3)}'`);
  exportTargets();
  const changed = importTargets();
  assert.equal(changed.status, 0, changed.stderr);
  assert.match(changed.stdout, /schools: 1 exported, 0 inserted, 1 updated/);
  assert.equal(run(`SELECT "MinimumScore"::text FROM curriculum.target_schools`), '495.50000');

  run(`INSERT INTO coaching.target_catalog ("Id","CatalogType","Source","SourceId","Name","City","District","ScoreType","IsActive","MinimumScore")
       VALUES ('${id(7)}','School','meb-lgs','1','Yeni Lise','ANKARA','ÇANKAYA','LGS',true,600);
       UPDATE coaching.target_catalog SET "Name" = 'Bilgisayar Müh.' WHERE "Id" = '${id(1)}';`);
  exportTargets();
  const refused = importTargets();
  assert.notEqual(refused.status, 0);
  assert.match(refused.stderr, /ck_target_school/);
  assert.equal(run(`SELECT count(*) FROM curriculum.target_schools`), '1');
  assert.equal(run(`SELECT "Name" FROM curriculum.target_programs WHERE "Id" = '${id(1)}'`), 'Bilgisayar Mühendisliği');
});
