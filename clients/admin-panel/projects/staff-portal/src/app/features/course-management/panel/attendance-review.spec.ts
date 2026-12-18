import { parseScore, reviewSummary } from './sections/attendance.component';

// 18.12.2026: the teacher writes a note, a score and feedback in class; no student submission needed.
describe('homework review helpers', () => {
  it('reads a score with a dot or a comma and up to two decimals', () => {
    expect(parseScore(null)).toBeNull();
    expect(parseScore('  ')).toBeNull();
    expect(parseScore(85)).toBe(85);
    expect(parseScore('80,55')).toBe(80.55);
    expect(parseScore('100')).toBe(100);
    expect(parseScore('0')).toBe(0);
  });

  it('refuses scores outside 0–100 or with more than two decimals', () => {
    expect(parseScore('100,01')).toBe('invalid');
    expect(parseScore('-1')).toBe('invalid');
    expect(parseScore('80,555')).toBe('invalid');
    expect(parseScore('seksen')).toBe('invalid');
  });

  it('sums up score, note and feedback under the student name', () => {
    expect(reviewSummary({ note: null, score: null, feedback: null })).toBe('');
    expect(reviewSummary({ note: '3. soru boş', score: 72.5, feedback: 'Tekrar et.' }))
      .toBe('Puan 72,5 · Not: 3. soru boş · Geri bildirim yazıldı');
    expect(reviewSummary({ note: null, score: 0, feedback: null })).toBe('Puan 0');
  });
});
