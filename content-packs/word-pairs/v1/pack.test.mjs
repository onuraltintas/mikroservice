import test from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';

// Decision 26.12.2026: "Kelime Çiftleri" for four age groups with five levels each, from the approved word list.
const read = name => fs.readFileSync(new URL(name, import.meta.url), 'utf8').replace(/\r\n/g, '\n');
const settings = JSON.parse(read('./settings.json'));
const pool = JSON.parse(read('./pairs.json'));
// Seconds per level, from the design document.
const ages = {
  '10000000-0000-0000-0000-000000000001': ['young', [150, 140, 130, 125, 120]],
  '10000000-0000-0000-0000-000000000002': ['young', [125, 115, 110, 105, 100]],
  '10000000-0000-0000-0000-000000000004': ['adult', [110, 105, 100, 95, 90]],
  '10000000-0000-0000-0000-000000000003': ['adult', [110, 105, 100, 95, 90]]
};

test('twenty exercises: four age groups with levels one to five and unique ids', () => {
  assert.equal(settings.exercises.length, 20);
  assert.equal(new Set([settings.type.id, ...settings.exercises.map(row => row.id)]).size, 21);
  for (const row of [settings.type, ...settings.exercises])
    assert.match(row.id, /^[0-9a-f]{8}-[0-9a-f]{4}-5[0-9a-f]{3}-[89ab][0-9a-f]{3}-[0-9a-f]{12}$/);
  for (const age of Object.keys(ages))
    assert.deepEqual(settings.exercises.filter(row => row.ageGroupId === age).map(row => row.level), [1, 2, 3, 4, 5]);
  assert.equal(settings.type.name, 'WordPairs');
  assert.equal(settings.type.displayName, 'Kelime Çiftleri');
  assert.equal(settings.type.engineType, 'word_pairs');
  assert.equal(settings.type.category, 'attention-and-eye-movement');
});

test('every exercise has the approved words of its age and level, and the decided rounds and time', () => {
  for (const row of settings.exercises) {
    const [band, times] = ages[row.ageGroupId];
    assert.equal(row.title, `Kelime Çiftleri (Seviye ${row.level})`);
    assert.deepEqual(row.configuration, { engineType: 'word_pairs', difficultyLevel: row.level,
      engineConfig: { pairs: pool[band][row.level], rounds: 3, cardsPerRound: 12, differentPerRound: 4, timeLimit: times[row.level - 1] } });
    assert.equal(row.configuration.engineConfig.pairs.length, 24);
  }
});

test('the rendered SQL is the template with the approved settings', () => {
  assert.equal(read('./apply.sql'), read('./apply.template.sql').replace('{{SETTINGS}}', read('./settings.json').trimEnd()));
});
