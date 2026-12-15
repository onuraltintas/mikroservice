import { ageOf, formatBirthDate } from './student-age';

// 15.12.2026: age calculation (Turkey date) and dd.MM.yyyy formatting for student birth dates.
describe('student-age helpers', () => {
  it('returns full years on the birthday itself (Turkey UTC+3)', () => {
    expect(ageOf('2015-03-14', new Date('2026-03-14T10:00:00+03:00'))).toBe(11);
    // 21:00Z on March 13 is already 00:00 on March 14 in Turkey.
    expect(ageOf('2015-03-14', new Date('2026-03-13T21:00:00Z'))).toBe(11);
  });

  it('subtracts one year the day before the birthday', () => {
    expect(ageOf('2015-03-14', new Date('2026-03-13T12:00:00+03:00'))).toBe(10);
    expect(ageOf('2015-03-14', new Date('2026-03-13T20:59:59Z'))).toBe(10);
  });

  it('returns null for missing, empty, invalid or future birth dates', () => {
    const today = new Date('2026-12-15T12:00:00+03:00');
    expect(ageOf(null, today)).toBeNull();
    expect(ageOf(undefined, today)).toBeNull();
    expect(ageOf('', today)).toBeNull();
    expect(ageOf('14.03.2015', today)).toBeNull();
    expect(ageOf('2027-01-01', today)).toBeNull();
  });

  it('formats ISO dates as Turkish dd.MM.yyyy', () => {
    expect(formatBirthDate('2015-03-14')).toBe('14.03.2015');
    expect(formatBirthDate(null)).toBe('');
    expect(formatBirthDate(undefined)).toBe('');
    expect(formatBirthDate('bad')).toBe('');
  });
});
