// Program revision v7 (decision 26.12.2026): once a week the warm-up is Kelime Çiftleri instead of Hedef Avı.
// Everything else stays as in v6. This file imports nothing: the release directory holds a flat copy of it.

export const WORD_PAIRS_DAYS = [6, 13, 18, 25];

export function revisePattern(pattern) {
  const revised = structuredClone(pattern);
  for (const day of WORD_PAIRS_DAYS) {
    const slots = revised[`week${Math.ceil(day / 7)}`][`day${(day - 1) % 7 + 1}`];
    if (slots[0].type !== 'TargetHunt') throw new Error(`Unexpected warm-up on day ${day}: ${slots[0].type}`);
    slots[0].type = 'WordPairs';
  }
  return revised;
}

// Open days of an active assignment keep every exercise except the warm-up of the four days, which moves to Kelime
// Çiftleri at the level that day already had. Finished, started and past days (protectedDays) are not touched.
export function reviseAssignedSchedule(progress, program, exercises) {
  if (!progress.schedule) return null;
  const catalogue = new Map(exercises.map(exercise => [exercise.id, exercise]));
  return progress.schedule.map(slot => {
    const day = (slot.WeekNumber - 1) * 7 + slot.DayNumber;
    if (slot.Order !== 1 || !WORD_PAIRS_DAYS.includes(day) || progress.protectedDays.includes(day)) return structuredClone(slot);
    const current = catalogue.get(slot.ExerciseId);
    if (!current || current.ageId !== program.ageId) throw new Error(`Invalid assigned exercise age/scope on day ${day}`);
    if (current.type === 'WordPairs') return structuredClone(slot);
    if (current.type !== 'TargetHunt') throw new Error(`Unexpected warm-up on day ${day}: ${current.type}`);
    const next = exercises.filter(item => item.type === 'WordPairs' && item.ageId === program.ageId && item.level === current.level)
      .sort((left, right) => left.id.localeCompare(right.id))[0];
    if (!next) throw new Error(`Missing exercise: ${program.age}/WordPairs/${current.level}`);
    return { ...slot, ExerciseId: next.id };
  });
}
