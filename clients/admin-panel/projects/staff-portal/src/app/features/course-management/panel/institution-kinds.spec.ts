import { describe, expect, it } from 'vitest';
import {
  ARTS_AND_SPORTS, INSTITUTION_KINDS, INSTITUTION_KIND_LABEL, capacitiesFor, courseIdeasFor, fieldExamples, groupIdeasFor, institutionKindValue
} from './institution-kinds';

describe('institution kinds (15.12.2026: arts, music and sports)', () => {
  it('offers the arts kind with the value the server stores', () => {
    expect(institutionKindValue('ArtsAndSports')).toBe(ARTS_AND_SPORTS);
    expect(INSTITUTION_KINDS.map(kind => kind.value).sort()).toEqual([1, 2, 3, 4, 5]);
    expect(INSTITUTION_KIND_LABEL.ArtsAndSports).toBe('Sanat, müzik ve spor');
    expect(institutionKindValue(null)).toBeNull();
  });

  it('suggests lessons, age groups and small rooms for an arts academy', () => {
    expect(courseIdeasFor(5).map(idea => idea.name)).toContain('Piyano');
    expect(courseIdeasFor(5).map(idea => idea.name)).not.toContain('LGS Matematik');
    expect(groupIdeasFor(5)).toContain('7-10 yaş');
    expect(groupIdeasFor(5)).not.toContain('8-A');
    expect(capacitiesFor(5)[0]).toBe(1);
    expect(fieldExamples('ArtsAndSports').course).toBe('Piyano');
  });

  it('keeps the school-style suggestions for the other kinds', () => {
    expect(courseIdeasFor(null).map(idea => idea.name)).toContain('LGS Matematik');
    expect(groupIdeasFor(2)).toContain('8-A');
    expect(capacitiesFor(3)).toEqual([6, 8, 10, 12, 16, 20, 25, 30]);
    expect(fieldExamples('PrivateCourse').group).toBe('8-A');
  });
});
