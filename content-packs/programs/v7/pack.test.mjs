import test from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import { WORD_PAIRS_DAYS, reviseAssignedSchedule, revisePattern } from './rules.mjs';

// Decision 26.12.2026 (programs v7): once a week the warm-up is Kelime Çiftleri instead of Hedef Avı.
const read = file => JSON.parse(fs.readFileSync(new URL(file, import.meta.url), 'utf8'));
const source = read('../v6/programs.json');
const programs = read('./programs.json');
const catalogue = read('../../word-pairs/v1/settings.json');
const days = pattern => Array.from({ length: 28 }, (_, index) => pattern[`week${Math.floor(index / 7) + 1}`][`day${index % 7 + 1}`]);

test('keeps every program field; v6 is the previous pattern', () => {
  assert.equal(programs.length, 20);
  for (const [index, program] of programs.entries()) {
    const { pattern, previousPattern, ...rest } = program;
    const { pattern: v6Pattern, previousPattern: _, previousDescription: __, ...v6Rest } = source[index];
    assert.deepEqual(rest, v6Rest);
    assert.deepEqual(previousPattern, v6Pattern);
    assert.equal(pattern.placementLevel, v6Pattern.placementLevel);
  }
});

test('swaps only the four warm-ups', () => {
  assert.deepEqual(WORD_PAIRS_DAYS, [6, 13, 18, 25]);
  for (const program of programs) {
    const before = days(program.previousPattern);
    days(program.pattern).forEach((day, index) => {
      if (!WORD_PAIRS_DAYS.includes(index + 1)) return assert.deepEqual(day, before[index]);
      assert.deepEqual(before[index][0], { type: 'TargetHunt', count: 1, difficulty: program.level });
      assert.deepEqual(day, [{ type: 'WordPairs', count: 1, difficulty: program.level }, ...before[index].slice(1)]);
    });
  }
});

test('warm-up and task totals', () => {
  for (const program of programs) {
    const count = types => days(program.pattern).filter(day => types.includes(day[0].type)).length;
    assert.deepEqual([count(['EyeTracking', 'Saccade', 'Fixation']), count(['TargetHunt']), count(['SchulteTable']), count(['WordPairs'])], [12, 6, 6, 4]);
    assert.equal(days(program.pattern).flat().length, program.age === 'Child' ? 168 : 182);
  }
  assert.equal(programs.flatMap(program => days(program.pattern).flat()).length, 3570);
});

test('every WordPairs slot exists in the catalogue', () => {
  const list = Array.isArray(catalogue) ? catalogue : Object.values(catalogue).find(Array.isArray);
  for (const program of programs)
    assert.ok(list.some(item => item.ageGroupId === program.ageId && item.level === program.level), `${program.age}/${program.level}`);
});

const program = programs.find(item => item.age === 'Child' && item.level === 3);
const exercises = [...new Set(programs.flatMap(item => [...days(item.pattern), ...days(item.previousPattern)].flat().map(slot => slot.type)))]
  .flatMap(type => [1, 2, 3, 4, 5].flatMap(level => (type === 'Comprehension' ? ['learning', 'evaluation'] : [null])
    .map(mode => ({ id: `${type}-${level}${mode ? `-${mode}` : ''}`, type, ageId: program.ageId, level, mode }))));
const assigned = (levelOf = () => 3) => days(program.previousPattern).flatMap((day, index) => day.map((slot, position) => ({
  WeekNumber: Math.floor(index / 7) + 1, DayNumber: index % 7 + 1, Order: position + 1,
  ExerciseId: `${slot.type}-${levelOf(index + 1)}${slot.comprehensionMode ? `-${slot.comprehensionMode}` : ''}` })));
const dayOf = slot => (slot.WeekNumber - 1) * 7 + slot.DayNumber;
const warmup = (schedule, day) => schedule.find(slot => dayOf(slot) === day && slot.Order === 1);

test('open schedules change one exercise, at the level the day already had', () => {
  const schedule = assigned(day => day === 13 ? 4 : 3);
  const updated = reviseAssignedSchedule({ schedule, protectedDays: [1, 2, 3, 4, 5, 6] }, program, exercises);
  const expected = structuredClone(schedule);
  warmup(expected, 13).ExerciseId = 'WordPairs-4';
  warmup(expected, 18).ExerciseId = 'WordPairs-3';
  warmup(expected, 25).ExerciseId = 'WordPairs-3';
  assert.deepEqual(updated, expected);
  assert.equal(warmup(updated, 6).ExerciseId, 'TargetHunt-3');
});

test('revising twice changes nothing; an unassigned schedule stays empty', () => {
  const once = reviseAssignedSchedule({ schedule: assigned(), protectedDays: [] }, program, exercises);
  assert.deepEqual(reviseAssignedSchedule({ schedule: once, protectedDays: [] }, program, exercises), once);
  assert.equal(reviseAssignedSchedule({ schedule: null, protectedDays: [] }, program, exercises), null);
});

test('unexpected data stops the revision', () => {
  const schedule = assigned();
  warmup(schedule, 18).ExerciseId = 'SchulteTable-3';
  assert.throws(() => reviseAssignedSchedule({ schedule, protectedDays: [] }, program, exercises), /day 18/);
  assert.doesNotThrow(() => reviseAssignedSchedule({ schedule, protectedDays: [18] }, program, exercises));
  assert.throws(() => reviseAssignedSchedule({ schedule: assigned(), protectedDays: [] }, program,
    exercises.filter(item => item.type !== 'WordPairs')), /Missing exercise/);
  assert.throws(() => reviseAssignedSchedule({ schedule: assigned(), protectedDays: [] }, { ...program, ageId: 'other' }, exercises), /age/);
  const pattern = structuredClone(program.previousPattern);
  pattern.week1.day6[0].type = 'Saccade';
  assert.throws(() => revisePattern(pattern), /day 6/);
});
