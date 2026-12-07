import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';

// Static checks of the first curriculum import (ADR-003, step 2). The PostgreSQL rehearsal is
// tests/E2E/curriculum-import.postgres.test.mjs.
const read = path => readFileSync(new URL(path, import.meta.url), 'utf8');
const root = path => readFileSync(new URL(`../../../${path}`, import.meta.url), 'utf8');
const exportSql = read('./export.sql');
const importSql = read('./import.sql');

const exported = () => [...exportSql.matchAll(/^  '(\w+)', \(SELECT/gm)].map(m => m[1]);
const imported = () => [...importSql.matchAll(/jsonb_to_recordset\(j -> '(\w+)'\)/g)].map(m => m[1]);

test('the export reads Koçluk read-only, takes the curriculum study data and leaves student data out', () => {
  assert.match(exportSql, /BEGIN TRANSACTION ISOLATION LEVEL REPEATABLE READ READ ONLY;/);
  assert.doesNotMatch(exportSql, /\b(INSERT|UPDATE|DELETE|TRUNCATE|DROP|ALTER)\b/i);
  for (const column of ['CreatedAt', 'UpdatedBy'])
    assert.doesNotMatch(exportSql, new RegExp(`"${column}"`), `${column} is Koçluk bookkeeping.`);
  // Decision 07.12.2026: study data that describes the curriculum moves to curriculum-service with the same ids.
  for (const column of ['EstimatedMinutes', 'YieldWeight']) assert.match(exportSql, new RegExp(`"${column}"`));
  for (const table of ['study_catalog_exam_sessions', 'outcome_duration_estimates', 'study_catalog_topic_outcome_shares'])
    assert.match(exportSql, new RegExp(`FROM coaching\\.${table}\\b`), `${table} moves to curriculum-service.`);
  for (const table of ['study_plan_tasks', 'study_plan_task_outcomes', 'student_learning_contexts'])
    assert.doesNotMatch(exportSql, new RegExp(table), `${table} is student data and stays in Koçluk.`);
  assert.match(exportSql, /NULL::uuid AS "ParentOutcomeId"/, 'Micro outcomes are new; Koçluk has none.');
});

test('every exported list is imported, in parent-first order', () => {
  assert.deepEqual(imported(), exported().flatMap(key => [key, key]), 'Each list is upserted, then verified.');
  assert.deepEqual(exported(), ['exams', 'versions', 'lessons', 'units', 'topics', 'officialEditions', 'officialTopics', 'outcomes',
    'outcomeSources', 'topicOutcomes', 'yksScopes', 'editionLessonBindings', 'examSessions', 'durationEstimates', 'topicOutcomeShares']);
});

test('the import is one transaction that never deletes and refuses a partial result', () => {
  assert.equal((importSql.match(/^BEGIN;$/gm) ?? []).length, 1);
  assert.equal((importSql.match(/^COMMIT;$/gm) ?? []).length, 1);
  assert.doesNotMatch(importSql, /\b(DELETE FROM|TRUNCATE|DROP TABLE|ALTER TABLE)\b/i);
  assert.match(importSql, /\\copy curriculum_import_doc \(doc\) FROM pstdin/);
  assert.match(importSql, /IF row\.matching <> row\.exported THEN\s+RAISE EXCEPTION/);
  assert.match(importSql, /IF total_inserted \+ total_updated > 0 THEN\s+INSERT INTO curriculum\.change_sets/);
  assert.match(importSql, /'kind', 'baseline'/);
  for (const conflict of importSql.matchAll(/ON CONFLICT \(([^)]+)\) DO UPDATE SET [^\n]+\n\s+WHERE \(([^)]+)\) IS DISTINCT FROM/g))
    assert.ok(conflict[2].length > 0, `${conflict[1]}: only changed rows are updated`);
});

test('the imported columns are the curriculum tables\' columns, and the test schema matches the EF model', () => {
  const ddl = root('tests/E2E/fixtures/curriculum-import/curriculum-schema.sql');
  const ddlColumns = Object.fromEntries([...ddl.matchAll(/CREATE TABLE curriculum\.(\w+) \(\n([\s\S]*?)\n\);/g)]
    .map(([, table, body]) => [table, [...body.matchAll(/^  "(\w+)" /gm)].map(m => m[1]).sort()]));
  for (const [, table, columns] of importSql.matchAll(/INSERT INTO curriculum\.(\w+) AS t \(([^)]+)\)/g))
    assert.deepEqual(columns.split(', ').map(x => x.replaceAll('"', '')).sort(), ddlColumns[table], table);

  const snapshot = root('services/curriculum-service/Curriculum.Infrastructure/Migrations/CurriculumDbContextModelSnapshot.cs');
  const model = {};
  for (const [, body] of snapshot.matchAll(/modelBuilder\.Entity\("Curriculum\.Domain\.\w+", b =>\s*\{([\s\S]*?)\n                \}\);/g)) {
    const table = body.match(/b\.ToTable\("(\w+)", "curriculum"/)?.[1];
    // The identity column is named twice (property, then UseIdentityByDefaultColumn).
    if (table) model[table] = [...new Set([...body.matchAll(/b\.(?:Property|PrimitiveCollection)<[^>]+>\("(\w+)"\)/g)].map(m => m[1]))].sort();
  }
  assert.deepEqual(model, ddlColumns, 'Regenerate the test schema when the curriculum model changes.');
});
