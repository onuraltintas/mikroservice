import { ExamOption, LessonOption } from './content-studio.service';

/**
 * 10.12.2026 (kullanıcı isteği): müfredattaki yer bir sihirbazla seçilir: önce kademe, sonra sınav, sonra ders, ünite ve
 * konu. Müfredat servisinde sınavın kademe bilgisi yok; kademe sınav kodundan çıkarılır. Tanınmayan bir kod "Diğer
 * sınavlar"a düşer, sınavı olmayan dersler "Sınava bağlı olmayan dersler"e; böylece hiçbir ders ulaşılamaz kalmaz.
 */
export type StageTone = 'info' | 'violet' | 'success' | 'orange' | 'honey' | 'neutral';

export interface StudyStage { key: string; label: string; hint: string; tone: StageTone; matches(code: string | null): boolean }

export const STUDY_STAGES: readonly StudyStage[] = [
  { key: 'ortaokul', label: 'Ortaokul', hint: 'LGS', tone: 'info', matches: c => c === 'LGS' },
  { key: 'lise', label: 'Lise ve YKS', hint: 'TYT, AYT, YDT', tone: 'violet', matches: c => !!c && /^(TYT|AYT|YDT)/.test(c) },
  { key: 'ogretmen', label: 'Öğretmen adayı', hint: 'AGS ve ÖABT', tone: 'success', matches: c => !!c && /^(AGS|OABT)/.test(c) },
  { key: 'dil', label: 'Yabancı dil', hint: 'YDS ve YÖKDİL', tone: 'orange', matches: c => !!c && /^(YDS|YOKDIL)/.test(c) },
  { key: 'destek', label: 'Destek paketleri', hint: 'Temel destek', tone: 'honey', matches: c => c === 'TDP' }
];

const OTHER: StudyStage = { key: 'diger', label: 'Diğer sınavlar', hint: 'Kademesi belirsiz', tone: 'neutral', matches: () => true };
export const NO_EXAM = '__none__';
const SCHOOL: StudyStage = { key: 'okul', label: 'Sınava bağlı olmayan', hint: 'Okul dersleri', tone: 'neutral', matches: c => c === null };

/** The stage an exam code belongs to. */
export function stageOf(code: string | null): StudyStage {
  if (code === null || code === NO_EXAM) return SCHOOL;
  return STUDY_STAGES.find(s => s.matches(code)) ?? OTHER;
}

export interface StageChoice { stage: StudyStage; exams: (ExamOption & { lessons: number })[]; lessons: number }

/** The stages that have at least one lesson, each with its exams that have lessons, in the curriculum's exam order. */
export function stageChoices(exams: ExamOption[], lessons: LessonOption[]): StageChoice[] {
  const perExam = new Map<string, number>();
  for (const l of lessons) { const key = l.examCode ?? NO_EXAM; perExam.set(key, (perExam.get(key) ?? 0) + 1); }
  const order = [...STUDY_STAGES, OTHER, SCHOOL];
  const choices = order.map(stage => ({ stage, exams: [] as (ExamOption & { lessons: number })[], lessons: 0 }));
  const known = new Set(exams.map(e => e.code));
  const options = [...exams, ...[...perExam.keys()].filter(k => !known.has(k) && k !== NO_EXAM).map(code => ({ code, name: code }))];
  for (const e of options) {
    const count = perExam.get(e.code) ?? 0;
    if (!count) continue;
    const choice = choices[order.indexOf(stageOf(e.code))];
    choice.exams.push({ ...e, lessons: count }); choice.lessons += count;
  }
  const school = choices[order.length - 1];
  school.lessons = perExam.get(NO_EXAM) ?? 0;
  return choices.filter(c => c.lessons > 0);
}

/** Difficulty 1–5 in words, for the segmented control. */
export const DIFFICULTY_LABELS = ['Çok kolay', 'Kolay', 'Orta', 'Zor', 'Çok zor'];
