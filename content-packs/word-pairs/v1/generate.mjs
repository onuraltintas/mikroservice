import { createHash } from 'node:crypto';
import { readFileSync, writeFileSync } from 'node:fs';

// Kelime Çiftleri v1 (decision 26.12.2026). Time limits are product settings, not validated norms.
const pool = JSON.parse(readFileSync(new URL('./pairs.json', import.meta.url), 'utf8'));
// Each age group: [word pool, time limit in seconds for levels 1–5]
const ages = {
  '10000000-0000-0000-0000-000000000001': ['young', [150, 140, 130, 125, 120]], // Çocuk 9–12
  '10000000-0000-0000-0000-000000000002': ['young', [125, 115, 110, 105, 100]], // Genç 13–16
  '10000000-0000-0000-0000-000000000004': ['adult', [110, 105, 100, 95, 90]], // Genç yetişkin 17–21
  '10000000-0000-0000-0000-000000000003': ['adult', [110, 105, 100, 95, 90]] // Yetişkin 22+
};

// Stable name-based UUIDs (version 5 layout) so re-generation keeps the same ids.
const uuid = name => {
  const bytes = createHash('sha1').update(`word-pairs-v1:${name}`).digest().subarray(0, 16);
  bytes[6] = (bytes[6] & 0x0f) | 0x50;
  bytes[8] = (bytes[8] & 0x3f) | 0x80;
  const hex = bytes.toString('hex');
  return `${hex.slice(0, 8)}-${hex.slice(8, 12)}-${hex.slice(12, 16)}-${hex.slice(16, 20)}-${hex.slice(20)}`;
};

const type = {
  id: uuid('type'),
  name: 'WordPairs',
  displayName: 'Kelime Çiftleri',
  description: 'Neredeyse aynı yazılan iki kelimeyi ayırt etme; yalnızca kelimeleri farklı olan kartlara dokunma.',
  engineType: 'word_pairs',
  iconName: 'compare_arrows',
  colorCode: '#f57c00',
  category: 'attention-and-eye-movement'
};
const exercises = Object.entries(ages).flatMap(([ageGroupId, [band, times]]) => times.map((timeLimit, index) => ({
  id: uuid(`${ageGroupId}:${index + 1}`),
  ageGroupId,
  level: index + 1,
  title: `Kelime Çiftleri (Seviye ${index + 1})`,
  description: 'Her kartta iki kelime var. Kelimeler farklıysa karta dokun, aynıysa geç.',
  configuration: {
    engineType: 'word_pairs',
    engineConfig: { pairs: pool[band][index + 1], rounds: 3, cardsPerRound: 12, differentPerRound: 4, timeLimit },
    difficultyLevel: index + 1
  }
})));

// One exercise per line keeps the word lists reviewable.
const json = `{\n"type": ${JSON.stringify(type)},\n"exercises": [\n${exercises.map(row => JSON.stringify(row)).join(',\n')}\n]\n}`;
writeFileSync(new URL('./settings.json', import.meta.url), json + '\n');
const template = readFileSync(new URL('./apply.template.sql', import.meta.url), 'utf8');
writeFileSync(new URL('./apply.sql', import.meta.url), template.replace('{{SETTINGS}}', json));
console.log(`Generated ${exercises.length} word pair exercises.`);
