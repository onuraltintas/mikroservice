import { Lesson } from './learning-api';

/** 11.12.2026: what a student studies for (sign-up's first step, Profilim); the panel puts these lessons first. */
export type Stage = 'lgs' | 'yks' | 'dil' | 'ogretmen';
export const STAGES: readonly { id: Stage; name: string; hint: string; mark: string }[] = [
  { id: 'lgs', name: 'Ortaokul ve LGS', hint: '5, 6, 7 ve 8. sınıf; LGS konuları', mark: '8' },
  { id: 'yks', name: 'Lise ve YKS', hint: 'TYT, AYT ve 9–12. sınıf dersleri', mark: 'Y' },
  { id: 'dil', name: 'Yabancı dil', hint: 'YDT, YDS ve YÖKDİL', mark: 'D' },
  { id: 'ogretmen', name: 'Öğretmen adayı', hint: 'AGS ve ÖABT alanları', mark: 'Ö' }
];

export function stageName(stage: string | null | undefined): string { return STAGES.find(s => s.id === stage)?.name ?? ''; }

/** Whether a lesson belongs to the goal (by its exam, or by its grade for school lessons). */
export function lessonFits(stage: string | null | undefined, lesson: Pick<Lesson, 'examCode' | 'grade'>): boolean {
  const exam = (lesson.examCode ?? '').toUpperCase();
  const grade = lesson.grade ?? 0;
  switch (stage) {
    case 'lgs': return exam === 'LGS' || (grade >= 5 && grade <= 8);
    case 'yks': return exam === 'TYT' || exam === 'AYT' || exam === 'TDP' || (grade >= 9 && grade <= 12);
    case 'dil': return exam === 'YDT' || exam === 'YDS' || exam === 'YOKDIL';
    case 'ogretmen': return exam === 'AGS' || exam.startsWith('OABT');
    default: return false;
  }
}

/** The goal's lessons first, the rest after, each in the catalog's order. */
export function byGoal<T extends Pick<Lesson, 'examCode' | 'grade'>>(stage: string | null | undefined, lessons: T[]): T[] {
  if (!stage) return lessons;
  return [...lessons.filter(l => lessonFits(stage, l)), ...lessons.filter(l => !lessonFits(stage, l))];
}

const PENDING = 'maxogren.goal';

/** The choice made at sign-up, kept on this device until the first sign-in saves it to the account. */
export const pendingGoal = {
  set(stage: Stage): void { try { globalThis.localStorage?.setItem(PENDING, stage); } catch { /* storage blocked: chosen again on the panel */ } },
  get(): Stage | null {
    try { const value = globalThis.localStorage?.getItem(PENDING); return STAGES.some(s => s.id === value) ? value as Stage : null; } catch { return null; }
  },
  clear(): void { try { globalThis.localStorage?.removeItem(PENDING); } catch { /* nothing to clear */ } }
};
