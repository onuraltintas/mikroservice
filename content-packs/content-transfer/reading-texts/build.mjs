// ADR-002 F5: builds the content service's Hızlı Okuma transfer payload from speed-reading text packs.
// usage: node build.mjs <pack folder with texts.json and questions.json>... > payload.json
import { readFileSync } from 'node:fs';
import { join } from 'node:path';

const folders = process.argv.slice(2);
if (folders.length === 0) { console.error('usage: node build.mjs <pack folder>...'); process.exit(2); }
const texts = []; const questions = [];
for (const folder of folders) {
  for (const t of JSON.parse(readFileSync(join(folder, 'texts.json'), 'utf8')))
    texts.push({ id: t.id, title: t.title, content: t.content, category: t.category ?? null, difficultyLevel: t.difficultyLevel ?? null,
      language: t.language ?? 'tr', tags: t.tags ?? null, wordCount: t.wordCount ?? null, recommendedMinLevel: t.recommendedMinLevel ?? null,
      recommendedMaxLevel: t.recommendedMaxLevel ?? null, targetAgeGroupId: t.targetAgeGroupId ?? null });
  for (const q of JSON.parse(readFileSync(join(folder, 'questions.json'), 'utf8')))
    questions.push({ id: q.id, readingTextId: q.readingTextId, questionText: q.questionText, optionA: q.optionA, optionB: q.optionB, optionC: q.optionC,
      optionD: q.optionD, correctAnswer: q.correctAnswer, explanation: q.explanation ?? null, difficultyLevel: q.difficultyLevel ?? null,
      bloomLevel: q.bloomLevel ?? null, orderIndex: q.orderIndex ?? null, paragraph: q.paragraph ?? null });
}
process.stdout.write(JSON.stringify({ texts, questions }));
