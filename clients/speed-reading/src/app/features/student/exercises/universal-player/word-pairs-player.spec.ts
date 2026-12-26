import { TestBed } from '@angular/core/testing';
import { HttpErrorResponse } from '@angular/common/http';
import { of, throwError } from 'rxjs';
import { ExercisePlayerComponent } from './exercise-player.component';
import { WordPairsBoardComponent, WordPairsListComponent } from './word-pairs-board.component';
import { WordPairsEngine } from './engines/word-pairs.engine';
import { exerciseTypeLabel } from '../../../../shared/utils/exercise-type-label';

// Decision 26.12.2026: screens of "Kelime Çiftleri".
describe('Kelime Çiftleri screens', () => {
  const cards = Array.from({ length: 36 }, (_, index) => index % 12 < 4
    ? { first: `kasa${index}`, second: `masa${index}` } : { first: `ev${index}`, second: `ev${index}` });

  function engine(actions: any[] = []): WordPairsEngine {
    const value = new WordPairsEngine();
    const none = () => undefined;
    value.initialize({ serverAuthoritative: true, engineConfig: {},
      sessionData: { wordPairsCards: cards, wordPairsCardsPerRound: 12, totalSteps: 12, timeLimitSeconds: 120 } },
      { onStart: none, onPause: none, onResume: none, onComplete: none, onError: none, onStateChange: none,
        onStepComplete: none, onAction: action => actions.push(action) });
    value.start();
    return value;
  }

  function board(value: WordPairsEngine) {
    const fixture = TestBed.createComponent(WordPairsBoardComponent);
    fixture.componentInstance.engine = value;
    fixture.detectChanges();
    const element = fixture.nativeElement as HTMLElement;
    const refresh = () => { fixture.componentRef.changeDetectorRef.markForCheck(); fixture.detectChanges(); };
    return { fixture, element, refresh, buttons: () => [...element.querySelectorAll<HTMLButtonElement>('.word-pair-card')] };
  }

  it('names each card with both words and tells right from wrong in words', () => {
    const value = engine(); const { buttons, refresh, element } = board(value);
    expect(buttons().length).toBe(12);
    expect(buttons()[0].getAttribute('aria-label')).toBe('kasa0, masa0');
    buttons()[0].click(); buttons()[5].click(); refresh();
    expect(buttons()[0].getAttribute('aria-label')).toBe('kasa0, masa0: doğru');
    expect(buttons()[5].getAttribute('aria-label')).toBe('ev5, ev5: yanlış');
    expect(buttons()[0].querySelector('.material-icons')?.textContent?.trim()).toBe('check');
    expect(element.querySelector('[role=status]')?.textContent).toContain('Bu iki kelime aynı.');
    value.destroy();
  });

  it('is one tab stop and moves between cards with the arrow keys', () => {
    const value = engine(); const { buttons, fixture, refresh } = board(value);
    document.body.appendChild(fixture.nativeElement);
    expect(buttons().filter(button => button.tabIndex === 0).length).toBe(1);
    buttons()[0].focus();
    buttons()[0].dispatchEvent(new KeyboardEvent('keydown', { key: 'ArrowRight', bubbles: true })); refresh();
    expect(document.activeElement).toBe(buttons()[1]); expect(buttons()[1].tabIndex).toBe(0);
    fixture.nativeElement.remove(); value.destroy();
  });

  it('shows the four pairs of the round after "Turu bitir" and goes on with "Sonraki tur"', () => {
    const value = engine(); const { element, refresh, buttons } = board(value);
    buttons()[1].click(); refresh();
    const button = (text: string) => [...element.querySelectorAll('button')].find(item => item.textContent?.includes(text))!;
    button('Turu bitir').click(); refresh();
    const rows = [...element.querySelectorAll('.word-pairs-list li')].map(row => row.textContent);
    expect(rows.length).toBe(4);
    expect(rows.filter(text => text?.includes('Kaçırdın')).length).toBe(3);
    expect(rows[1]).toContain('Buldun');
    expect([...element.querySelectorAll('.word-pairs-list li:first-child mark')].map(mark => mark.textContent)).toEqual(['k', 'm']);
    document.body.appendChild(element);
    button('Sonraki tur').click(); refresh();
    expect(document.activeElement).toBe(buttons()[0]); element.remove();
    expect(value.getRound()).toBe(2); expect(buttons()[0].getAttribute('aria-label')).toBe('kasa12, masa12');
    value.destroy();
  });

  it('lists missed pairs without a verdict when asked', () => {
    const value = engine(); value.endRound();
    const fixture = TestBed.createComponent(WordPairsListComponent);
    fixture.componentInstance.pairs = value.getMissedPairs(); fixture.componentInstance.showVerdict = false;
    fixture.detectChanges();
    expect(fixture.nativeElement.querySelectorAll('li').length).toBe(4);
    expect(fixture.nativeElement.textContent).not.toContain('Kaçırdın');
    value.destroy();
  });

  function player(value: any): any {
    const component = Object.create(ExercisePlayerComponent.prototype) as any;
    Object.assign(component, { sessionId: 'session', engine: value, exercisePhase: 'exercise', isAssessmentMode: false,
      isPauseTransitionPending: false, result: null, error: null, actionQueue: Promise.resolve(),
      engineState: { isRunning: true, isPaused: false, isCompleted: false }, cdr: { detectChanges: () => undefined },
      isPreviewSession: () => false, isTachistoscopeMode: () => false, isFixationMode: () => false, isSaccadeMode: () => false, showToast: () => undefined,
      sessionService: { pauseSession: jasmine.createSpy('pause').and.returnValue(of({})),
        resumeSession: jasmine.createSpy('resume').and.returnValue(of({})) } });
    return component;
  }

  it('pauses with an unsent tap, stays paused while offline, and tells the server before going on', async () => {
    const actions: any[] = []; const value = engine(actions); const component = player(value);
    component.engineState = value.state;
    value.reconcileServerResponse(actions[0], { isValid: false });
    component.actionQueue = Promise.reject(new Error('offline')); component.actionQueue.catch(() => undefined);
    const { pauseSession, resumeSession } = component.sessionService;
    pauseSession.and.returnValue(throwError(() => new HttpErrorResponse({ status: 0, error: new ProgressEvent('error') })));
    expect(component.canAutoPause()).toBeTrue();
    await component.togglePause();
    expect(value.state.isPaused).toBeTrue(); expect(value.state.isRunning).toBeTrue(); expect(component.error).toBeNull();
    await component.togglePause();
    expect(value.state.isPaused).toBeTrue(); expect(resumeSession).not.toHaveBeenCalled(); expect(component.error).toBeNull();
    pauseSession.and.returnValue(of({}));
    await component.togglePause();
    expect(pauseSession).toHaveBeenCalledBefore(resumeSession);
    expect(value.state.isPaused).toBeFalse(); expect(actions[1].actionId).toBe(actions[0].actionId);
    value.destroy();
  });

  it('pauses on the server in a round, and never in the review', async () => {
    const actions: any[] = []; const value = engine(actions); const component = player(value);
    expect(component.usesServerPause()).toBeTrue();
    value.reconcileServerResponse(actions[0], { isValid: true, feedbackData: { hits: [], falseTaps: [], timeElapsed: 0 } });
    expect(component.canAutoPause()).toBeTrue();
    value.endRound();
    value.reconcileServerResponse(actions[1], { isValid: true, feedbackData: { hits: [], falseTaps: [], timeElapsed: 0 } });
    expect(component.canAutoPause()).toBeFalse();
    await component.togglePause();
    expect(component.sessionService.pauseSession).not.toHaveBeenCalled();
    value.destroy();
  });

  it('has a Turkish name and the attention tone', () => {
    expect(exerciseTypeLabel('WordPairs')).toBe('Kelime Çiftleri');
    expect(player(engine()).getEngineTone()).toBe('mint');
  });
});
