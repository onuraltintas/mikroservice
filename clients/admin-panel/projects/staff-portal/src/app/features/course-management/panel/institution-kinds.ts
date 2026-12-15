/**
 * Institution kinds and what each one suggests (15.12.2026). The kind restricts nothing: it only chooses the example
 * course and group names, room sizes and placeholders, so that an art and music academy is not offered "LGS Matematik"
 * and "8-A" (first real institution: an art and music academy that will add painting and sports later).
 */
export type InstitutionKindKey = 'School' | 'PrivateCourse' | 'StudyCenter' | 'OnlinePlatform' | 'ArtsAndSports';

export const ARTS_AND_SPORTS = 5;

export const INSTITUTION_KINDS = [
  { value: 2, label: 'Kurs / dershane', hint: 'LGS, YKS, dil ve benzeri kurslar', key: 'PrivateCourse' },
  { value: 5, label: 'Sanat, müzik ve spor', hint: 'Müzik, resim, dans, spor ve benzeri kurslar', key: 'ArtsAndSports' },
  { value: 3, label: 'Etüt merkezi', hint: 'Etüt, ödev ve okul destek dersleri', key: 'StudyCenter' },
  { value: 1, label: 'Okul', hint: 'Okul bünyesindeki kurslar', key: 'School' },
  { value: 4, label: 'Çevrim içi', hint: 'Dersler internetten yapılıyor', key: 'OnlinePlatform' }
] as const;

export const INSTITUTION_KIND_LABEL: Record<InstitutionKindKey, string> = {
  School: 'Okul', PrivateCourse: 'Kurs / dershane', StudyCenter: 'Etüt merkezi', OnlinePlatform: 'Çevrim içi',
  ArtsAndSports: 'Sanat, müzik ve spor'
};

export const COURSE_IDEAS: Record<number, { name: string; subject: string }[]> = {
  2: [{ name: 'LGS Matematik', subject: 'Matematik' }, { name: 'LGS Fen Bilimleri', subject: 'Fen Bilimleri' }, { name: 'LGS Türkçe', subject: 'Türkçe' },
    { name: 'YKS Matematik', subject: 'Matematik' }, { name: 'YKS Türkçe', subject: 'Türkçe' }, { name: 'İngilizce', subject: 'İngilizce' }],
  3: [{ name: 'Ödev etüdü', subject: 'Etüt' }, { name: 'Matematik etüdü', subject: 'Matematik' }, { name: 'Okuma etüdü', subject: 'Türkçe' },
    { name: 'Fen etüdü', subject: 'Fen Bilimleri' }],
  1: [{ name: 'Destekleme ve yetiştirme', subject: 'Genel' }, { name: 'Matematik kursu', subject: 'Matematik' }, { name: 'İngilizce kursu', subject: 'İngilizce' }],
  4: [{ name: 'Canlı Matematik', subject: 'Matematik' }, { name: 'Canlı İngilizce', subject: 'İngilizce' }, { name: 'Birebir özel ders', subject: 'Özel ders' }],
  5: [{ name: 'Piyano', subject: 'Müzik' }, { name: 'Gitar', subject: 'Müzik' }, { name: 'Keman', subject: 'Müzik' },
    { name: 'Bağlama', subject: 'Müzik' }, { name: 'Şan (vokal)', subject: 'Müzik' }, { name: 'Resim', subject: 'Resim' },
    { name: 'Seramik', subject: 'Resim' }, { name: 'Dans', subject: 'Dans' }, { name: 'Bale', subject: 'Dans' },
    { name: 'Satranç', subject: 'Satranç' }, { name: 'Yüzme', subject: 'Spor' }, { name: 'Jimnastik', subject: 'Spor' }]
};

const SCHOOL_GROUPS = ['5-A', '6-A', '7-A', '8-A', '8-B', '9-A', '10-A', '11-A', '12-A', 'Hafta içi', 'Hafta sonu', 'Mezun'];
const ARTS_GROUPS = ['4-6 yaş', '7-10 yaş', '11-14 yaş', 'Yetişkin', 'Başlangıç', 'Orta', 'İleri', 'Hafta içi', 'Hafta sonu'];
const SCHOOL_CAPACITIES = [6, 8, 10, 12, 16, 20, 25, 30];
const ARTS_CAPACITIES = [1, 2, 4, 6, 8, 10, 12, 16, 20];

export function courseIdeasFor(kind: number | null): { name: string; subject: string }[] { return COURSE_IDEAS[kind ?? 2] ?? COURSE_IDEAS[2]; }
export function groupIdeasFor(kind: number | null): string[] { return kind === ARTS_AND_SPORTS ? ARTS_GROUPS : SCHOOL_GROUPS; }
export function capacitiesFor(kind: number | null): number[] { return kind === ARTS_AND_SPORTS ? ARTS_CAPACITIES : SCHOOL_CAPACITIES; }

/** The kind's number from the name the server sends ("ArtsAndSports" → 5), or null. */
export function institutionKindValue(key: string | null | undefined): number | null {
  return INSTITUTION_KINDS.find(kind => kind.key === key)?.value ?? null;
}

/** Example text in the course, group and homework fields. */
export function fieldExamples(key: string | null | undefined): { course: string; subject: string; group: string; homework: string } {
  return key === 'ArtsAndSports'
    ? { course: 'Piyano', subject: 'Müzik', group: '7-10 yaş başlangıç', homework: 'Günde 15 dakika gam çalışması' }
    : { course: 'LGS Matematik', subject: 'Matematik', group: '8-A', homework: 'Kesirler, sayfa 46–50' };
}
