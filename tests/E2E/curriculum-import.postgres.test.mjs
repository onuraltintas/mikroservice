import { test, before, after } from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync, writeFileSync, mkdtempSync, rmSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import { spawnSync } from 'node:child_process';

// Rehearses content-packs/curriculum-import/v1 (ADR-003, step 2) on a disposable database that holds the Koçluk catalog
// tables and the curriculum schema side by side:
//   CURRICULUM_IMPORT_TEST_DATABASE_URL=postgres://user:pass@127.0.0.1:5432/postgres \
//   node --test tests/E2E/curriculum-import.postgres.test.mjs
// In production the two schemas live in different databases; the pack never reads one from the other.
const serverUrl = process.env.CURRICULUM_IMPORT_TEST_DATABASE_URL;
const skip = !serverUrl && 'set CURRICULUM_IMPORT_TEST_DATABASE_URL';
const file = path => readFileSync(new URL(`../../${path}`, import.meta.url), 'utf8');
const database = `curriculum_import_test_${process.pid}`;
const databaseUrl = () => { const url = new URL(serverUrl); url.pathname = `/${database}`; return url.toString(); };
const psql = (args, input, url = databaseUrl()) => spawnSync('psql', [url, '-X', '-v', 'ON_ERROR_STOP=1', ...args],
  { input, encoding: 'utf8', timeout: 300000, maxBuffer: 64 * 1024 * 1024 });
const run = (sql, url) => {
  const result = psql(['-qAt'], sql, url);
  assert.equal(result.status, 0, result.stderr || result.error?.message);
  return result.stdout.trim();
};
const notices = result => result.stderr.split('\n').filter(x => x.includes('NOTICE:')).map(x => x.split('NOTICE:')[1].trim());

let work;
const exportCatalog = () => {
  const result = spawnSync('psql', [databaseUrl(), '-X', '-qAt', '-v', 'ON_ERROR_STOP=1', '-f', join(work, 'export.sql')],
    { encoding: 'utf8', env: { ...process.env, PGOPTIONS: '-c default_transaction_read_only=on' }, maxBuffer: 64 * 1024 * 1024 });
  assert.equal(result.status, 0, result.stderr);
  writeFileSync(join(work, 'catalog.json'), result.stdout);
  return result.stdout;
};
const importCatalog = () => psql(['-q', '-f', join(work, 'import.sql')], readFileSync(join(work, 'catalog.json'), 'utf8'));

const id = n => `00000000-0000-4000-8000-${String(n).padStart(12, '0')}`;
const seed = `
INSERT INTO coaching.study_catalog_exams VALUES
  ('f0ca1000-0000-4000-8000-000000000001','LGS','Liselere Geçiş Sistemi',0,true),('f0ca1000-0000-4000-8000-000000000002','TYT','Temel Yeterlilik Testi',1,true),
  ('f0ca1000-0000-4000-8000-000000000003','AYT','Alan Yeterlilik Testleri',2,true),('f0ca1000-0000-4000-8000-000000000004','YDT','Yabancı Dil Testi',3,true),
  ('f0ca1000-0000-4000-8000-000000000005','TDP','Temel Destek Paketleri',4,true),('${id(1)}','AGS','Akademi Giriş "Sınavı" \\ MEB',5,true);
INSERT INTO coaching.study_catalog_exam_sessions VALUES ('${id(2)}','f0ca1000-0000-4000-8000-000000000002','2027-06-19','2027',null,null);
INSERT INTO coaching.curriculum_versions ("Id","Code","Name","VersionLabel","ValidFromYear","ValidToYear","Source","SourceUrl","IsPublished")
  VALUES ('${id(3)}','coaching-approved-catalog-2026-10','Onaylı katalog','2026.1',2026,2027,'kanka',null,true);
INSERT INTO coaching.study_catalog_lessons VALUES ('${id(4)}','km','tyt-mat','TYT Matematik',null,'TYT','${id(3)}',true);
INSERT INTO coaching.study_catalog_units VALUES ('${id(5)}','km','tyt-mat-u1','${id(4)}','Sayılar',1,true);
INSERT INTO coaching.study_catalog_topics VALUES
  ('${id(6)}','km','tyt-mat-t1','${id(4)}','${id(5)}',null,'Temel Kavramlar',1,null,true,4),
  ('${id(7)}','km','tyt-mat-t1-1','${id(4)}','${id(5)}','${id(6)}','Rakam ve Sayı',1,90,true,5);
INSERT INTO coaching.official_curriculum_editions VALUES
  ('${id(8)}','YKS-2026-MAT','TYT',null,'Matematik',2026,2027,'https://www.osym.gov.tr/yks',repeat('a',64),'https://www.osym.gov.tr/kapsam',repeat('a',64));
INSERT INTO coaching.official_curriculum_topics VALUES ('${id(9)}','${id(8)}','MAT.1','Sayılar',2,null);
INSERT INTO coaching.study_catalog_outcomes VALUES
  ('${id(10)}','${id(8)}','${id(9)}','MAT.1.1','Rakam ile sayıyı ayırt eder.',E'Not\\nikinci satır',3,'Official',null,1,false),
  ('${id(11)}','${id(8)}','${id(9)}','S.1','Beceri','',null,'ExamSkill','https://www.osym.gov.tr/beceri',2,false);
INSERT INTO coaching.study_catalog_outcome_sources VALUES ('${id(12)}','${id(10)}','kanka','k-1');
INSERT INTO coaching.study_catalog_topic_outcomes VALUES
  ('${id(7)}','${id(10)}',true,false,'KM2','${id(13)}','2026-11-01 10:00:00+03'),('${id(7)}','${id(11)}',false,false,'KM2',null,null);
INSERT INTO coaching.study_catalog_yks_scopes VALUES ('${id(7)}','TYT','TYT','TYT.MAT',null,'ÖSYM 2026',ARRAY['${id(11)}']::uuid[]);
INSERT INTO coaching.official_curriculum_lesson_bindings VALUES ('${id(8)}','${id(4)}');`;

before(() => {
  if (skip) return;
  work = mkdtempSync(join(tmpdir(), 'curriculum-import-'));
  for (const name of ['export.sql', 'import.sql']) writeFileSync(join(work, name), file(`content-packs/curriculum-import/v1/${name}`));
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

test('the export is one line of JSON with Koçluk ids, the curriculum study data and no student data', { skip }, () => {
  const text = exportCatalog();
  assert.equal(text.trim().split('\n').length, 1);
  const catalog = JSON.parse(text);
  assert.equal(catalog.format, 'curriculum-import/v1');
  assert.equal(catalog.topics.find(x => x.Id === id(7)).ParentId, id(6));
  assert.ok(catalog.outcomes.every(x => x.ParentOutcomeId === null), 'Koçluk has no micro outcomes yet.');
  for (const field of ['CreatedAt', 'Version'])
    assert.doesNotMatch(text, new RegExp(`"${field}"`), `${field} is Koçluk bookkeeping.`);
  // Decision 07.12.2026: topic minutes and yield, exam sessions, estimates and shares describe the curriculum.
  assert.ok(catalog.topics.every(x => 'EstimatedMinutes' in x && 'YieldWeight' in x));
  assert.equal(catalog.examSessions.length, 1);
  assert.deepEqual([catalog.durationEstimates, catalog.topicOutcomeShares], [[], []]);
  assert.doesNotMatch(text, /"(TaskId|CodeSnapshot)"/, 'Student records stay in Koçluk.');
});

test('the first import inserts everything with the same ids and records one baseline change set; the second changes nothing', { skip }, () => {
  exportCatalog();
  const first = importCatalog();
  assert.equal(first.status, 0, first.stderr);
  assert.ok(notices(first).includes('exams: 6 exported, 1 inserted, 0 updated, 6 matching'), notices(first).join('\n'));
  assert.ok(notices(first).includes('topics: 2 exported, 2 inserted, 0 updated, 2 matching'));
  assert.ok(notices(first).includes('curriculum-import/v1: 16 inserted, 0 updated; change set 1'), notices(first).join('\n'));
  assert.equal(run(`SELECT "Name" FROM curriculum.exams WHERE "Id" = '${id(1)}'`), 'Akademi Giriş "Sınavı" \\ MEB');
  assert.equal(run(`SELECT "Notes" FROM curriculum.outcomes WHERE "Id" = '${id(10)}'`), 'Not\nikinci satır');
  assert.equal(run(`SELECT "ExcludedOutcomeIds"::text FROM curriculum.yks_scopes`), `{${id(11)}}`);
  assert.equal(run(`SELECT "Payload"->>'kind' FROM curriculum.change_sets WHERE "Sequence" = 1`), 'baseline');

  const second = importCatalog();
  assert.equal(second.status, 0, second.stderr);
  assert.ok(notices(second).includes('curriculum-import/v1: 0 inserted, 0 updated; nothing changed'), notices(second).join('\n'));
  assert.equal(run('SELECT count(*) FROM curriculum.change_sets'), '1');
});

test('a changed Koçluk record is updated in place and recorded as a new change set; nothing is ever deleted', { skip }, () => {
  run(`UPDATE coaching.study_catalog_topics SET "Name" = 'Rakam, Sayı ve Basamak', "YieldWeight" = 2 WHERE "Id" = '${id(7)}';
       DELETE FROM coaching.study_catalog_outcome_sources;`);
  exportCatalog();
  const result = importCatalog();
  assert.equal(result.status, 0, result.stderr);
  assert.ok(notices(result).includes('topics: 2 exported, 0 inserted, 1 updated, 2 matching'), notices(result).join('\n'));
  assert.ok(notices(result).includes('curriculum-import/v1: 0 inserted, 1 updated; change set 2'), notices(result).join('\n'));
  assert.equal(run(`SELECT "Name" FROM curriculum.topics WHERE "Id" = '${id(7)}'`), 'Rakam, Sayı ve Basamak');
  assert.equal(run('SELECT count(*) FROM curriculum.outcome_sources'), '1', 'The import never deletes; removals are decided in curriculum-service.');
});

test('a conflicting record stops the import and keeps nothing', { skip }, () => {
  run(`INSERT INTO curriculum.lessons VALUES ('${id(20)}','km','tyt-fiz','TYT Fizik',null,'TYT',null,true);
       INSERT INTO coaching.study_catalog_lessons VALUES ('${id(21)}','km','tyt-fiz','TYT Fizik',null,'TYT',null,true);
       UPDATE coaching.study_catalog_exams SET "Name" = 'Akademi Giriş Sınavı' WHERE "Id" = '${id(1)}';`);
  exportCatalog();
  const before = run('SELECT count(*) FROM curriculum.change_sets');
  const result = importCatalog();
  assert.notEqual(result.status, 0);
  assert.match(result.stderr, /IX_lessons_Source_SourceId|duplicate key/);
  assert.equal(run(`SELECT "Name" FROM curriculum.exams WHERE "Id" = '${id(1)}'`), 'Akademi Giriş "Sınavı" \\ MEB', 'The exam change was rolled back too.');
  assert.equal(run('SELECT count(*) FROM curriculum.change_sets'), before);
});

test('standard input must be one curriculum-import/v1 export', { skip }, () => {
  const empty = psql(['-q', '-f', join(work, 'import.sql')], '');
  assert.notEqual(empty.status, 0);
  assert.match(empty.stderr, /standard input is not one curriculum-import\/v1 export/);
  const other = psql(['-q', '-f', join(work, 'import.sql')], '{"format":"something-else"}\n');
  assert.notEqual(other.status, 0);
});

// ADR-003, step 3 (shadow mode): the curriculum service's snapshot and Koçluk's copy are read by the generated queries
// (tools/curriculum/curriculum_shadow_gen.py) and compared row by row the way CurriculumShadowComparer does.
const generatedQuery = path => file(path).split('"""\n')[1].split('\n""";')[0];
const snapshotQuery = () => generatedQuery('services/curriculum-service/Curriculum.Infrastructure/CurriculumSnapshotSql.cs');
const copyQuery = () => generatedQuery('services/coaching-service/Coaching.Infrastructure/Catalogs/CurriculumShadowSql.cs');
const shape = () => [...file('services/coaching-service/Coaching.Application/CatalogAdministration/CurriculumShadowShape.cs')
  .matchAll(/new\("(\w+)", "\w+", \[([^\]]*)\], \[([^\]]*)\]\)/g)]
  .map(([, name, keys, columns]) => ({ name, keys: JSON.parse(`[${keys}]`), columns: JSON.parse(`[${columns}]`) }));
const readAs = (sql, timeZone) => {
  const result = spawnSync('psql', [databaseUrl(), '-X', '-qAt', '-v', 'ON_ERROR_STOP=1'], { input: `${sql};`, encoding: 'utf8',
    env: { ...process.env, PGOPTIONS: `-c default_transaction_read_only=on -c TimeZone=${timeZone}` }, maxBuffer: 64 * 1024 * 1024 });
  assert.equal(result.status, 0, result.stderr);
  return JSON.parse(result.stdout);
};
const compare = (curriculum, coaching) => {
  const differences = [];
  for (const { name, keys, columns } of shape()) {
    const index = rows => new Map(rows.map(row => [keys.map(key => row[key]).join('/'), row]));
    const ours = index(coaching[name]), theirs = index(curriculum[name]);
    for (const [key, row] of theirs) {
      if (!ours.has(key)) { differences.push(`${name} ${key} only in curriculum`); continue; }
      const changed = columns.filter(column => JSON.stringify(row[column] ?? null) !== JSON.stringify(ours.get(key)[column] ?? null));
      if (changed.length) differences.push(`${name} ${key} ${changed.join(',')}`);
    }
    for (const key of ours.keys()) if (!theirs.has(key)) differences.push(`${name} ${key} only in Koçluk`);
  }
  return differences;
};

test('shadow mode: after the import the snapshot and Koçluk\'s copy agree row by row, in any session time zone', { skip }, () => {
  run(`DELETE FROM curriculum.lessons WHERE "Id" = '${id(20)}'; DELETE FROM coaching.study_catalog_lessons WHERE "Id" = '${id(21)}';`);
  exportCatalog();
  assert.equal(importCatalog().status, 0);
  const snapshot = readAs(snapshotQuery(), 'Asia/Tokyo');
  const copy = readAs(copyQuery(), 'UTC');
  assert.equal(snapshot.sequence, 3);
  assert.equal(copy.sequence, undefined);
  assert.ok(copy.outcomes.every(row => !('ParentOutcomeId' in row)) && snapshot.outcomes.every(row => 'ParentOutcomeId' in row));
  assert.equal(snapshot.topicOutcomes.find(row => row.IsApproved).ReviewedAt, '2026-11-01T07:00:00.000000Z');
  assert.deepEqual(compare(snapshot, copy), [`outcomeSources ${id(12)} only in curriculum`],
    'The import never deletes: a removal is a difference until curriculum-service decides it.');
  run(`DELETE FROM curriculum.outcome_sources WHERE "Id" = '${id(12)}';`);
  assert.deepEqual(compare(readAs(snapshotQuery(), 'UTC'), readAs(copyQuery(), 'Europe/Istanbul')), []);
});

test('shadow mode: a change made in Koçluk after the import shows as a difference and nothing is written', { skip }, () => {
  const before = run('SELECT md5(string_agg(t::text, \'|\' ORDER BY t::text)) FROM curriculum.topics t');
  run(`UPDATE coaching.study_catalog_topics SET "Name" = 'Rakamlar', "EstimatedMinutes" = 45 WHERE "Id" = '${id(7)}';
       UPDATE coaching.study_catalog_topic_outcomes SET "ReviewedAt" = "ReviewedAt" + interval '1 second' WHERE "OutcomeId" = '${id(10)}';`);
  assert.deepEqual(compare(readAs(snapshotQuery(), 'UTC'), readAs(copyQuery(), 'UTC')),
    [`topics ${id(7)} Name,EstimatedMinutes`, `topicOutcomes ${id(7)}/${id(10)} ReviewedAt`],
    'Topic minutes are curriculum study data now (07.12.2026) and are compared too.');
  assert.equal(run('SELECT md5(string_agg(t::text, \'|\' ORDER BY t::text)) FROM curriculum.topics t'), before);
  for (const sql of [snapshotQuery(), copyQuery()]) assert.doesNotMatch(sql, /\b(INSERT|UPDATE|DELETE|TRUNCATE|DROP|ALTER)\b/i);
});

// ADR-003, step 4a (change feed): the curriculum service records the edited rows by key (CurriculumChangeSql) and Koçluk
// applies a change set as ONE statement of data-modifying CTEs (CurriculumApplyStatement over CurriculumApplySql), writing only
// curriculum-owned columns. Generated by curriculum_sync_gen.py; the composition below mirrors CurriculumApplyStatement.Build.
const generatedLists = (path, pattern) => [...file(path).matchAll(pattern)];
const rowsByKey = () => Object.fromEntries(generatedLists('services/curriculum-service/Curriculum.Infrastructure/CurriculumChangeSql.cs',
  /new\("(\w+)", \[[^\]]*\], (?:true|false),\n\s+"""\n([\s\S]*?)\n"""\)/g).map(([, name, sql]) => [name, sql]));
const applyLists = () => generatedLists('services/coaching-service/Coaching.Infrastructure/Catalogs/CurriculumApplySql.cs',
  /new\("(\w+)", "\w+",\n\s+"""\n([\s\S]*?)\n""",\n\s+(?:"""\n([\s\S]*?)\n"""|null),\n\s+(?:"""\n([\s\S]*?)\n"""|null)\)/g)
  .map(([, name, upsert, del, prepare]) => ({ name, upsert, del, prepare }));
const literal = value => `$json$${JSON.stringify(value)}$json$::jsonb`;
const record = (list, keys) => JSON.parse(run(rowsByKey()[list].replace('@keys', literal(keys))));
const applyChange = ({ upserts = {}, deletes = {} }) => {
  const parts = [], up = [], down = [];
  applyLists().forEach((list, i) => {
    if (deletes[list.name]) { parts.push(`d_${i} AS (\n${list.del.replace('@rows', literal(deletes[list.name]))}\nRETURNING 1)`); down.push(`(SELECT count(*) FROM d_${i})`); }
  });
  applyLists().forEach((list, i) => {
    if (!upserts[list.name]) return;
    if (list.prepare) parts.push(`p_${i} AS (\n${list.prepare.replace('@rows', literal(upserts[list.name]))}\nRETURNING 1)`);
    parts.push(`u_${i} AS (\n${list.upsert.replace('@rows', literal(upserts[list.name]))}\nRETURNING 1)`); up.push(`(SELECT count(*) FROM u_${i})`);
  });
  return run(`WITH ${parts.join(',\n')}\nSELECT (${up.join(' + ') || 0})::integer || '/' || (${down.join(' + ') || 0})::integer`);
};

test('change feed: edited rows are recorded in the snapshot shape and applied to Koçluk\'s copy without touching Koçluk\'s columns', { skip }, () => {
  run(`UPDATE coaching.study_catalog_topics SET "Name" = 'Rakam, Sayı ve Basamak' WHERE "Id" = '${id(7)}';
       UPDATE coaching.study_catalog_topics k SET "EstimatedMinutes" = c."EstimatedMinutes" FROM curriculum.topics c WHERE k."Id" = c."Id";
       UPDATE coaching.study_catalog_topic_outcomes SET "ReviewedAt" = '2026-11-01 07:00:00+00' WHERE "OutcomeId" = '${id(10)}';
       INSERT INTO coaching.study_plan_task_outcomes VALUES ('${id(50)}','${id(10)}',null,null), ('${id(51)}','${id(10)}','ESKİ','Önceki metin');`);
  assert.deepEqual(compare(readAs(snapshotQuery(), 'UTC'), readAs(copyQuery(), 'UTC')), [], 'Start from a matching copy.');
  const minutes = run(`SELECT "EstimatedMinutes" || '/' || "YieldWeight" FROM coaching.study_catalog_topics WHERE "Id" = '${id(7)}'`);

  // Edits in the curriculum service: a renamed and deactivated topic, a new sub topic, a new version name, a rejected link
  // (links are never deleted), a removed edition–lesson binding, a reworded outcome.
  run(`UPDATE curriculum.topics SET "Name" = 'Rakamlar', "IsActive" = false WHERE "Id" = '${id(7)}';
       INSERT INTO curriculum.topics VALUES ('${id(40)}','km','tyt-mat-t1-2','${id(4)}','${id(5)}','${id(6)}','Basamak Değeri',2,true,null,3);
       UPDATE curriculum.versions SET "Name" = 'Onaylı katalog 2026' WHERE "Id" = '${id(3)}';
       UPDATE curriculum.topic_outcomes SET "IsRejected" = true WHERE "TopicId" = '${id(7)}' AND "OutcomeId" = '${id(11)}';
       DELETE FROM curriculum.edition_lesson_bindings WHERE "EditionId" = '${id(8)}' AND "LessonId" = '${id(4)}';
       UPDATE curriculum.outcomes SET "Name" = 'Rakam ile sayı arasındaki farkı açıklar.' WHERE "Id" = '${id(10)}';`);
  const topics = record('topics', [{ Id: id(40) }, { Id: id(7) }, { Id: id(7) }]);
  assert.deepEqual(topics.map(row => row.Id), [id(7), id(40)], 'Rows come once each, in key order.');
  assert.deepEqual(record('editionLessonBindings', [{ EditionId: id(8), LessonId: id(4) }]), [], 'A deleted binding has no row left to record.');
  assert.equal(record('topicOutcomes', [{ TopicId: id(7), OutcomeId: id(10) }])[0].ReviewedAt, '2026-11-01T07:00:00.000000Z');
  const change = { upserts: { topics, versions: record('versions', [{ Id: id(3) }]), outcomes: record('outcomes', [{ Id: id(10) }]),
    topicOutcomes: record('topicOutcomes', [{ TopicId: id(7), OutcomeId: id(11) }]) },
    deletes: { editionLessonBindings: [{ EditionId: id(8), LessonId: id(4) }] } };

  assert.equal(applyChange(change), '5/1');
  assert.equal(applyChange(change), '0/0', 'Applying the same change set again changes nothing.');
  assert.deepEqual(compare(readAs(snapshotQuery(), 'UTC'), readAs(copyQuery(), 'Asia/Tokyo')), []);
  assert.equal(run(`SELECT "EstimatedMinutes" || '/' || "YieldWeight" FROM coaching.study_catalog_topics WHERE "Id" = '${id(7)}'`), minutes,
    'Topic minutes and yield weight come from curriculum-service, unchanged here.');
  assert.equal(run(`SELECT coalesce("EstimatedMinutes"::text, '-') || '/' || "YieldWeight" FROM coaching.study_catalog_topics WHERE "Id" = '${id(40)}'`), '-/3');
  assert.equal(run(`SELECT "Version" || '/' || "UpdatedBy" FROM coaching.curriculum_versions WHERE "Id" = '${id(3)}'`), '2/curriculum-service');
  assert.equal(run(`SELECT string_agg("CodeSnapshot" || ': ' || "NameSnapshot", ' | ' ORDER BY "TaskId") FROM coaching.study_plan_task_outcomes`),
    'MAT.1.1: Rakam ile sayıyı ayırt eder. | ESKİ: Önceki metin', 'A study record keeps the text the student saw; an earlier capture stays.');
  for (const { upsert, del } of applyLists()) {
    assert.match(upsert, /^INSERT INTO coaching\.\w+ AS t /);
    assert.doesNotMatch(upsert, /"ParentOutcomeId"/);
    if (del) assert.match(del, /^DELETE FROM coaching\.(study_catalog_outcome_sources|study_catalog_yks_scopes|official_curriculum_lesson_bindings|study_catalog_exam_sessions) AS t/);
  }
});

test('change feed: a unit and its topics move to another lesson in one statement, which Koçluk\'s composite keys require', { skip }, () => {
  run(`INSERT INTO curriculum.lessons VALUES ('${id(41)}','km','tyt-mat-2','TYT Matematik',null,'TYT','${id(3)}',true);
       UPDATE curriculum.units SET "LessonId" = '${id(41)}' WHERE "Id" = '${id(5)}';
       UPDATE curriculum.topics SET "LessonId" = '${id(41)}' WHERE "UnitId" = '${id(5)}';`);
  const lessons = record('lessons', [{ Id: id(41) }]);
  const units = record('units', [{ Id: id(5) }]);
  const topics = record('topics', [{ Id: id(6) }, { Id: id(7) }, { Id: id(40) }]);
  assert.ok(topics.every(row => row.LessonId === id(41)));

  // Part by part, the unit's new lesson breaks its topics' composite key; the whole change at once does not.
  const lessonsFirst = psql(['-qAt'], `BEGIN; ${applyLists().find(x => x.name === 'lessons').upsert.replace('@rows', literal(lessons))};
    ${applyLists().find(x => x.name === 'units').upsert.replace('@rows', literal(units))}; ROLLBACK;`);
  assert.match(lessonsFirst.stderr, /violates foreign key constraint/);
  assert.equal(applyChange({ upserts: { lessons, units, topics } }), '5/0');
  assert.deepEqual(compare(readAs(snapshotQuery(), 'UTC'), readAs(copyQuery(), 'UTC')), []);
  assert.equal(run(`SELECT count(*) FROM coaching.study_catalog_topics WHERE "LessonId" = '${id(41)}'`), '3');
});

test('content packs record their edits with curriculum.record_change_set(), and Koçluk applies the change set', { skip }, () => {
  run(generatedQuery('services/curriculum-service/Curriculum.Infrastructure/CurriculumChangeFunctionSql.cs'));
  const before = Number(run('SELECT max("Sequence") FROM curriculum.change_sets'));
  run(`UPDATE curriculum.topics SET "Name" = 'Sayı Basamakları' WHERE "Id" = '${id(40)}';
       INSERT INTO curriculum.yks_scopes ("TopicId","ExamCode","ScoreType","TestCode","ForeignLanguage","Evidence","ExcludedOutcomeIds")
         VALUES ('${id(40)}','TYT','TYT','TYT.MAT',null,'ÖSYM 2027',ARRAY[]::uuid[]);
       DELETE FROM curriculum.yks_scopes WHERE "TopicId" = '${id(7)}';`);
  const sequence = run(`SELECT curriculum.record_change_set('KM4 paketi: basamaklar', null,
      ${literal({ topics: [{ Id: id(40) }, { Id: id(40) }], yksScopes: [{ TopicId: id(40), ScoreType: 'TYT', TestCode: 'TYT.MAT' }] })},
      ${literal({ yksScopes: [{ TopicId: id(7), ScoreType: 'TYT', TestCode: 'TYT.MAT' }] })})`);
  assert.equal(Number(sequence), before + 1);
  const payload = JSON.parse(run(`SELECT "Payload"::text FROM curriculum.change_sets WHERE "Sequence" = ${sequence}`));
  assert.equal(payload.format, 'curriculum-change/v1');
  assert.deepEqual(payload.upserts.topics.map(row => row.Name), ['Sayı Basamakları'], 'Each row once, as it now is.');
  assert.deepEqual(payload.upserts.topics, record('topics', [{ Id: id(40) }]), 'The same rows the service\'s recorder writes.');
  assert.equal(applyChange(payload), '2/1');
  assert.deepEqual(compare(readAs(snapshotQuery(), 'UTC'), readAs(copyQuery(), 'UTC')), []);

  assert.equal(run(`SELECT coalesce(curriculum.record_change_set('Boş', null, '{}'::jsonb)::text, 'null')`), 'null', 'Nothing touched, no change set.');
  for (const [call, message] of [
    [`'X', null, ${literal({ nodes: [{ Id: id(40) }] })}`, /unknown list/],
    [`'X', null, '{}'::jsonb, ${literal({ topicOutcomes: [{ TopicId: id(7), OutcomeId: id(10) }] })}`, /topic-outcome links rejected/],
    [`'X', null, ${literal({ topics: [{ Id: id(99) }] })}`, /topics: 1 of the recorded rows do not exist/],
    [`'X', null, '{}'::jsonb, ${literal({ yksScopes: [{ TopicId: id(40), ScoreType: 'TYT', TestCode: 'TYT.MAT' }] })}`, /still exists/],
  ]) {
    const result = psql(['-qAt'], `SELECT curriculum.record_change_set(${call});`);
    assert.notEqual(result.status, 0);
    assert.match(result.stderr, message);
  }
});
