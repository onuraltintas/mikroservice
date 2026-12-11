import { withAnswer } from './question-player';
import { studentClaims } from './session';
import { minutesText, percentText } from './learning-api';

const encode = (value: unknown) => btoa(JSON.stringify(value)).replace(/\+/g, '-').replace(/\//g, '_').replace(/=+$/, '');
const token = (claims: Record<string, unknown>) => `${encode({ alg: 'HS256' })}.${encode(claims)}.sig`;
const future = Math.floor(Date.now() / 1000) + 600;

describe('maxöğren', () => {
  it('opens a session only for a maxöğren student token that is still valid', () => {
    expect(studentClaims(token({ sub: 'u1', role: 'Student', platform_product: 'learning', exp: future, given_name: 'Ada' }))?.name).toBe('Ada');
    expect(studentClaims(token({ sub: 'u1', role: ['Student', 'Parent'], platform_product: 'learning', exp: future }))?.sub).toBe('u1');
    expect(studentClaims(token({ sub: 'u1', role: 'Student', platform_product: 'coaching', exp: future }))).toBeNull();
    expect(studentClaims(token({ sub: 'u1', role: 'Teacher', platform_product: 'learning', exp: future }))).toBeNull();
    expect(studentClaims(token({ sub: 'u1', role: 'Student', platform_product: 'learning', exp: 1 }))).toBeNull();
    expect(studentClaims('bozuk')).toBeNull();
  });

  it('keeps an empty part out of the answer, so it counts as left empty', () => {
    expect(withAnswer({}, 'a', 'B')).toEqual({ a: 'B' });
    expect(withAnswer({ a: 'B' }, 'a', '')).toEqual({});
    expect(withAnswer({ a: ['A'] }, 'a', [])).toEqual({});
    expect(withAnswer({ a: 1 }, 'b', {})).toEqual({ a: 1 });
    expect(withAnswer({}, 'a', false)).toEqual({ a: false });
    expect(withAnswer({}, 'a', 0)).toEqual({ a: 0 });
  });

  it('writes percentages and durations the Turkish way', () => {
    expect(percentText(86.4)).toBe('%86');
    expect(percentText(null)).toBe('—');
    expect(minutesText(65)).toBe('1 sa 5 dk');
    expect(minutesText(12)).toBe('12 dk');
    expect(minutesText(0)).toBe('0 dk');
    expect(minutesText(null)).toBe('—');
  });
});
