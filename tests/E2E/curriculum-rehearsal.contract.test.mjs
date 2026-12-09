import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';

// The curriculum release rehearsal (09.12.2026) runs the ADR-003 release path on a copy of the last Koçluk backup.
const read = path => readFileSync(new URL(`../../${path}`, import.meta.url), 'utf8');
const script = read('infrastructure/scripts/curriculum-rehearsal.sh');
const capture = read('infrastructure/rehearsal/curriculum/capture.sql');
const migrations = 'services/coaching-service/Coaching.Infrastructure/Data/Migrations/';
const tablesOf = file => [...read(migrations + file).matchAll(/^\s*"([a-z_]+)",?$/gm)].map(match => match[1]);

test('the rehearsal checks every table the Koçluk migrations move to the backup schema', () => {
  const moved = [...tablesOf('20261209090000_CurriculumCopyToBackupSchema.cs'), 'target_catalog', 'score_models', 'score_model_versions'];
  assert.equal(moved.length, 20, 'The runbook expects 20 tables in coaching_curriculum_backup.');
  const captured = [...capture.matchAll(/\('([a-z_]+)', (?:'[a-z_+]+'|NULL)\)/g)].map(match => match[1]);
  assert.deepEqual([...captured].sort(), [...moved].sort());
  assert.match(read(migrations + '20261209100000_TargetCatalogToBackupSchema.cs'), /"target_catalog"/);
});

test('the rehearsal never touches the live stack and prints no record contents', () => {
  const execs = [...script.matchAll(/docker exec ([^\n]*)/g)].map(match => match[1]);
  assert.ok(execs.length > 5);
  for (const line of execs) assert.match(line, /^(-[a-z] ([^ '"]*('[^']*'|"[^"]*")?[^ ]*) |-[a-z] )*"\$db"/, `docker exec only targets the rehearsal container: ${line}`);
  assert.match(script, /^db=curriculum-rehearsal-db$/m);
  assert.doesNotMatch(script, /docker compose/, 'The rehearsal starts its own containers, not the production project.');
  assert.match(script, /docker network create --internal "\$net"/);
  assert.match(script, /trap cleanup EXIT/);
  assert.match(script, /default_transaction_read_only=on/, 'Exports run read only, as in the pack READMEs.');
  assert.doesNotMatch(script, /cat "\$work\/[a-z-]+\.json"/, 'Exported catalogs are never printed.');
});

test('the rehearsal uses the rollback target the runbook names', () => {
  const target = '20261208100000_GoalTargetsWithoutCatalogLinks';
  assert.match(script, new RegExp(`--migrate-to ${target}`));
  assert.match(read('docs/CURRICULUM_CUTOVER_RUNBOOK.md'), new RegExp(`--migrate-to ${target}`));
  for (const name of ['capture.sql', 'counts.sql', 'keys.sql', 'check.sql', 'rollback-check.sql'])
    assert.match(script, new RegExp(`\\$sql/${name.replace('.', '\\.')}`), `${name} is run.`);
});
