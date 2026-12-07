import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { execFileSync } from 'node:child_process';
import { fileURLToPath } from 'node:url';
import { dirname, join } from 'node:path';
import { build } from './generate.mjs';

const directory = dirname(fileURLToPath(import.meta.url));
const read = name => readFileSync(join(directory, name), 'utf8');
const files = ['bands.json', 'apply.sql', 'rollback.sql'];
const { bands } = build();

test('generated files are current', () => {
  const before = files.map(read);
  execFileSync(process.execPath, [join(directory, 'generate.mjs')]);
  assert.deepEqual(files.map(read), before);
});

test('covers the 20 Hızlı Okuma exercises, one per age and level', () => {
  assert.equal(bands.length, 20);
  assert.equal(new Set(bands.map(band => band.id)).size, 20);
  assert.equal(new Set(bands.map(band => `${band.age}:${band.level}`)).size, 20);
});

test('only the lower limit moves, only down, and to the Kelime Gruplama lower limit', () => {
  const grouping = new Map(JSON.parse(read('../../shared-pool/v1/bands.json'))
    .map(band => [`${band.age.toLocaleLowerCase('tr')}:${band.level}`, band.to[0]]));
  for (const band of bands) {
    assert.equal(band.to[1], band.from[1], `${band.age} ${band.level} upper limit`);
    assert.ok(band.to[0] <= band.from[0], `${band.age} ${band.level} lower limit only goes down`);
    assert.equal(band.to[0], grouping.get(`${band.age.toLocaleLowerCase('tr')}:${band.level}`), `${band.age} ${band.level}`);
    assert.ok(band.to[0] >= 100, `${band.age} ${band.level} stays a real text`);
  }
});

test('SQL is guarded, idempotent and reversible', () => {
  const apply = read('apply.sql'), rollback = read('rollback.sql');
  assert.match(apply, /IF ready <> 20 THEN\s+RAISE EXCEPTION/);
  assert.match(apply, /t\.name = 'SpeedReading'/);
  assert.match(apply, /= \(b\.from_min, b\.from_max\)/);
  assert.match(rollback, /e\.updated_by = 'speed-reading-bands-v1'/);
  assert.match(rollback, /= \(b\.to_min, b\.to_max\)/);
  assert.doesNotMatch(apply + rollback, /maxWordCount}', to_jsonb|DELETE FROM|DROP TABLE speed_reading|TRUNCATE/);
  for (const band of bands) {
    const row = `('${band.id}'::uuid, ${band.from[0]}, ${band.from[1]}, ${band.to[0]}, ${band.to[1]})`;
    assert.ok(apply.includes(row) && rollback.includes(row), band.id);
  }
});
