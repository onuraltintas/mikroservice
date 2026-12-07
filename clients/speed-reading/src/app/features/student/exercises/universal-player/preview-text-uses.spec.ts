import { of, Subject } from 'rxjs';
import { ExercisePlayerComponent } from './exercise-player.component';
import {
  PREVIEW_TEXT_USES_LIMIT,
  readPreviewTextUses,
  recordPreviewTextUse,
  resetPreviewTextUsesMemory
} from './preview-text-uses';

describe('Preview text memory (07.12.2026)', () => {
  const key = (user: string) => `ho-preview-text-uses:${user}`;

  beforeEach(() => {
    localStorage.removeItem(key('admin'));
    localStorage.removeItem(key('other'));
    resetPreviewTextUsesMemory();
  });
  afterEach(() => {
    localStorage.removeItem(key('admin'));
    localStorage.removeItem(key('other'));
    resetPreviewTextUsesMemory();
  });

  it('keeps counts after a page reload', () => {
    recordPreviewTextUse('admin', 'a');
    recordPreviewTextUse('admin', 'a');
    recordPreviewTextUse('admin', 'b');
    resetPreviewTextUsesMemory(); // a reload drops everything but storage
    const uses = readPreviewTextUses('admin');
    expect(uses.get('a')).toBe(2);
    expect(uses.get('b')).toBe(1);
  });

  it('keeps each user separate', () => {
    recordPreviewTextUse('admin', 'a');
    expect(readPreviewTextUses('other').size).toBe(0);
  });

  it('ignores unreadable storage', () => {
    localStorage.setItem(key('admin'), '{not json');
    expect(readPreviewTextUses('admin').size).toBe(0);
    localStorage.setItem(key('admin'), JSON.stringify([['a', 2], ['b', 'x'], [3, 1], ['c', -1]]));
    expect([...readPreviewTextUses('admin')]).toEqual([['a', 2]]);
  });

  it('keeps working in this tab when storage refuses writes', () => {
    const setItem = spyOn(Storage.prototype, 'setItem').and.throwError('QuotaExceededError');
    recordPreviewTextUse('admin', 'a');
    expect(readPreviewTextUses('admin').get('a')).toBe(1);
    setItem.and.callThrough();
  });

  it('drops the oldest entries past the limit', () => {
    const many = Array.from({ length: PREVIEW_TEXT_USES_LIMIT }, (_, index) => [`t${index}`, 1]);
    localStorage.setItem(key('admin'), JSON.stringify(many));
    recordPreviewTextUse('admin', 'new');
    const uses = readPreviewTextUses('admin');
    expect(uses.size).toBe(PREVIEW_TEXT_USES_LIMIT);
    expect(uses.has('t0')).toBeFalse();
    expect(uses.get('new')).toBe(1);
  });

  function player(exerciseId: string, typeName: string, config: any, texts: any[]) {
    const component: any = Object.create(ExercisePlayerComponent.prototype);
    component.exercise = { id: exerciseId, difficultyLevel: 2, exerciseTypeName: typeName };
    component.parsedConfig = config;
    component.destroy$ = new Subject();
    component.authService = { currentUserValue: { id: 'admin' } };
    component.initializePreviewEngine = jasmine.createSpy();
    component.finishLoading = jasmine.createSpy();
    component.exerciseService = {
      getReadingTexts: jasmine.createSpy().and.returnValue(of(texts.map(text => ({ ...text, difficultyLevel: 2, isActive: true })))),
      getReadingText: jasmine.createSpy().and.callFake((id: string) =>
        of({ id, content: 'Bir iki üç dört beş.', difficultyLevel: 2, isActive: true, questions: [] }))
    };
    return component;
  }

  it('shows an unseen text first, across reloads and across exercises sharing the pool', () => {
    const texts = [{ id: 'a', wordCount: 5 }, { id: 'b', wordCount: 5 }, { id: 'c', wordCount: 5 }];
    const seen: string[] = [];
    const open = (exerciseId: string, typeName: string) => {
      const component = player(exerciseId, typeName, { engineType: 'word_highlight' }, texts);
      component.startPreviewSession();
      seen.push(component.backendSessionConfig.readingTextId ?? component.exerciseService.getReadingText.calls.mostRecent().args[0]);
      resetPreviewTextUsesMemory(); // every preview starts as if the page were reloaded
    };
    open('speed', 'SpeedReading');
    open('other-speed', 'SpeedReading');
    open('speed', 'SpeedReading');
    expect(new Set(seen).size).toBe(3);
    open('speed', 'SpeedReading');
    expect(readPreviewTextUses('admin').get(seen[3])).toBe(2);
  });
});
