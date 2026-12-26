import { WordPairsEngine, markDifference } from './word-pairs.engine';
import { EngineFactory } from './engine-factory';

function callbacks(overrides: Record<string, any> = {}) {
  return {
    onStart: () => undefined, onPause: () => undefined, onResume: () => undefined, onComplete: () => undefined,
    onError: () => undefined, onStateChange: () => undefined, onStepComplete: () => undefined, onAction: () => undefined,
    ...overrides
  };
}

const letters = [...'abcdefghijklmnoprstuvyzç'];
const pairs = letters.map(letter => [`k${letter}r`, `k${letter}l`]);
const engineConfig = { pairs, rounds: 3, cardsPerRound: 12, differentPerRound: 4, timeLimit: 120 };
// Cards 0–3 of every round differ; 4–11 are equal.
const cards = Array.from({ length: 36 }, (_, index) => index % 12 < 4
  ? { first: `f${index}a`, second: `f${index}b` } : { first: `s${index}`, second: `s${index}` });
const serverConfig = { serverAuthoritative: true, engineConfig,
  sessionData: { wordPairsCards: cards, wordPairsCardsPerRound: 12, totalSteps: 12, timeLimitSeconds: 120 } };

/** Plays the server: keeps the actions and answers the oldest unanswered one. */
function serverPlay(overrides: Record<string, any> = {}) {
  const actions: any[] = [], errors: string[] = []; let result: any = null, answered = 0;
  const server = { hits: [] as number[], falseTaps: [] as number[], round: 0, inReview: false, timeElapsed: 0, accuracy: 0, score: 0 };
  const engine = new WordPairsEngine();
  engine.initialize(serverConfig, callbacks({ onAction: (action: any) => actions.push(action),
    onError: (message: string) => errors.push(message), onComplete: (value: any) => result = value, ...overrides }));
  const answer = (extra: Record<string, any> = {}) => {
    const action = actions[answered++];
    if (action.action === 'word_pairs_tap') (action.index % 12 < 4 ? server.hits : server.falseTaps).push(action.index);
    const found = server.hits.filter(hit => Math.floor(hit / 12) === server.round).length;
    if (found === 4 || action.action === 'word_pairs_end_round') server.inReview = true;
    if (action.action === 'word_pairs_next_round') { server.round++; server.inReview = false; }
    engine.reconcileServerResponse(action, { isValid: true, isCompleted: false,
      feedbackData: { ...server, hits: [...server.hits], falseTaps: [...server.falseTaps] }, ...extra });
  };
  const tap = (index: number) => engine.handleInput({ type: 'tap', index });
  return { engine, actions, errors, server, answer, tap, result: () => result };
}

// Decision 26.12.2026: the student taps the cards whose two words differ, in three short rounds.
describe('WordPairsEngine', () => {
  beforeEach(() => { jasmine.clock().install(); jasmine.clock().mockDate(new Date(2026, 11, 26)); });
  afterEach(() => jasmine.clock().uninstall());

  it('is created by the engine factory for word_pairs', () => {
    expect(EngineFactory.create('word_pairs' as any) instanceof WordPairsEngine).toBeTrue();
  });

  it('marks a tap at once', () => {
    const { engine, answer, tap } = serverPlay();
    engine.start(); answer(); tap(0); tap(5);
    expect(engine.isHit(0)).toBeTrue(); expect(engine.isFalseTap(5)).toBeTrue();
    expect(engine.getFoundInRound()).toBe(1); expect(engine.getRoundCards().length).toBe(12);
    engine.destroy();
  });

  it('sends taps one by one and in order', () => {
    const { engine, actions, answer, tap } = serverPlay();
    engine.start(); tap(0); tap(5); tap(1); tap(1);
    expect(actions.map(action => action.action)).toEqual(['word_pairs_start']);
    answer(); expect(actions.length).toBe(2);
    answer(); answer(); answer();
    expect(actions.slice(1).map(action => action.index)).toEqual([0, 5, 1]);
    expect(engine.isAwaitingServer()).toBeFalse();
    engine.destroy();
  });

  it('keeps a failed tap for retry and holds later taps behind it', () => {
    const { engine, actions, errors, answer, tap } = serverPlay();
    engine.start(); answer(); tap(0); tap(1);
    engine.reconcileServerResponse(actions[1], { isValid: false });
    expect(engine.hasFailedAction()).toBeTrue(); expect(errors.length).toBe(1); expect(actions.length).toBe(2);
    expect(engine.isHit(0)).toBeTrue();
    engine.retryServerAction(); engine.retryServerAction();
    expect(actions.length).toBe(3); expect(actions[2].actionId).toBe(actions[1].actionId);
    engine.destroy();
  });

  it('opens the review at the fourth pair, stops the clock and ignores taps and pause there', () => {
    const { engine, actions, answer, tap } = serverPlay();
    engine.start(); answer();
    jasmine.clock().tick(5000);
    [0, 1, 2, 3].forEach(index => { tap(index); answer(); });
    expect(engine.isInReview()).toBeTrue();
    expect(engine.getReviewPairs().map(pair => pair.found)).toEqual([true, true, true, true]);
    const remaining = engine.getRemainingSeconds();
    jasmine.clock().tick(60000);
    tap(6); engine.pause();
    expect(engine.getRemainingSeconds()).toBe(remaining); expect(engine.isFalseTap(6)).toBeFalse();
    expect(engine.state.isPaused).toBeFalse();
    engine.nextRound(); answer();
    expect(actions[actions.length - 1].action).toBe('word_pairs_next_round');
    expect(engine.getRound()).toBe(2); expect(engine.isInReview()).toBeFalse();
    expect(engine.getRoundCards()[0].index).toBe(12);
    engine.destroy();
  });

  it('shows the missed pairs after ending a round early', () => {
    const { engine, answer, tap } = serverPlay();
    engine.start(); answer(); tap(2); answer(); engine.endRound(); answer();
    expect(engine.getReviewPairs().map(pair => pair.found)).toEqual([false, false, true, false]);
    expect(engine.getMissedPairs().length).toBe(3);
    engine.destroy();
  });

  it('pauses at once while a tap is being sent and holds the later taps until the resume', () => {
    const { engine, actions, answer, tap } = serverPlay();
    engine.start(); answer(); tap(0); tap(1); engine.pause();
    expect(engine.state.isPaused).toBeTrue();
    const remaining = engine.getRemainingSeconds();
    tap(2); expect(engine.isHit(2)).toBeFalse();
    answer(); jasmine.clock().tick(60000);
    expect(actions.length).toBe(2); expect(engine.getRemainingSeconds()).toBe(remaining);
    engine.resume();
    expect(actions.length).toBe(3); expect(actions[2].index).toBe(1);
    engine.destroy();
  });

  it('pauses after a failed send and sends that tap again on resume', () => {
    const { engine, actions, tap, answer } = serverPlay();
    engine.start(); answer(); tap(0);
    engine.reconcileServerResponse(actions[1], { isValid: false });
    engine.pause(); expect(engine.state.isPaused).toBeTrue();
    engine.retryServerAction(); expect(actions.length).toBe(2);
    engine.resume();
    expect(engine.hasFailedAction()).toBeFalse(); expect(actions[2].actionId).toBe(actions[1].actionId);
    engine.destroy();
  });

  it('sends the time on the screen, so an outage across a round end costs nothing', () => {
    const { engine, actions, server, answer, tap } = serverPlay();
    engine.start(); answer(); jasmine.clock().tick(5000);
    [0, 1, 2, 3].forEach(tap);
    engine.reconcileServerResponse(actions[1], { isValid: false });
    jasmine.clock().tick(30000); engine.nextRound(); jasmine.clock().tick(2000); tap(12);
    engine.retryServerAction();
    for (let sent = 0; sent < 6; sent++) { server.timeElapsed = 0; answer(); }
    expect(actions.filter(action => action.index === 12 || action.action === 'word_pairs_next_round').map(action => action.elapsedMs))
      .toEqual([5000, 7000]);
    expect(engine.state.timeElapsed).toBe(7000);
    engine.destroy();
  });

  it('follows the server clock when it is ahead', () => {
    const { engine, server, answer, tap } = serverPlay();
    engine.start(); answer(); tap(0); server.timeElapsed = 40000; answer();
    expect(engine.getRemainingSeconds()).toBe(80);
    engine.destroy();
  });

  it('reports one failed send once', () => {
    const { engine, actions, errors } = serverPlay();
    engine.start();
    engine.reconcileServerResponse(actions[0], { isValid: false, message: 'Sunucu iletisi' });
    engine.reconcileServerResponse(actions[0], { isValid: false });
    expect(errors).toEqual(['Sunucu iletisi']);
    engine.destroy();
  });

  it('finishes at the time limit after the waiting taps are sent', () => {
    const { engine, actions, answer, tap, result } = serverPlay();
    engine.start(); answer(); jasmine.clock().tick(119900); tap(0);
    jasmine.clock().tick(1000); tap(1);
    expect(actions[actions.length - 1].action).toBe('word_pairs_tap');
    answer();
    expect(actions[actions.length - 1].action).toBe('word_pairs_finish');
    answer({ isCompleted: true });
    expect(actions.filter(action => action.action === 'word_pairs_finish').length).toBe(1);
    expect(result().details.found).toBe(1);
    expect(engine.getMissedPairs().length).toBe(3);
  });

  it('takes the final score and marks from the server', () => {
    const { engine, answer, tap, server, result } = serverPlay();
    engine.start(); answer(); tap(0); server.score = 42; server.accuracy = 33; answer({ isCompleted: true });
    expect(result()).toEqual(jasmine.objectContaining({ score: 42, accuracy: 33, completedSteps: 1, totalSteps: 12 }));
  });

  it('plays without a server in the preview', () => {
    const engine = new WordPairsEngine(); let result: any = null;
    engine.initialize({ engineConfig }, callbacks({ onComplete: (value: any) => result = value }));
    engine.start();
    engine.getRoundCards().filter(card => card.first === card.second).slice(0, 7)
      .forEach(card => engine.handleInput({ type: 'tap', index: card.index }));
    for (let round = 1; round <= 3; round++) {
      expect(engine.getRound()).toBe(round);
      const different = engine.getRoundCards().filter(card => card.first !== card.second);
      expect(different.length).toBe(4);
      different.forEach(card => engine.handleInput({ type: 'tap', index: card.index }));
      if (round < 3) engine.nextRound();
    }
    expect(result.score).toBe(65); expect(result.errors).toBe(7);
  });

  it('spreads the different cards in the preview', () => {
    for (let game = 0; game < 50; game++) {
      const engine = new WordPairsEngine();
      engine.initialize({ engineConfig }, callbacks());
      const at = engine.getRoundCards().map((card, index) => card.first !== card.second ? index : -1).filter(index => index >= 0);
      expect(at.length).toBe(4);
      expect(at.some(index => at.includes(index + 1))).withContext(at.join()).toBeFalse();
      expect(at.filter(index => at.includes(index + 2)).length + at.filter(index => at.includes(index + 4)).length)
        .withContext(at.join()).toBeLessThanOrEqual(1);
    }
  });

  it('refuses to start without cards', () => {
    const errors: string[] = []; const engine = new WordPairsEngine();
    engine.initialize({ serverAuthoritative: true, engineConfig }, callbacks({ onError: (message: string) => errors.push(message) }));
    engine.start();
    expect(errors.length).toBe(1); expect(engine.state.isRunning).toBeFalse();
  });

  it('marks only the letters that differ', () => {
    const marked = (a: string, b: string) => markDifference(a, b).map(parts => parts.filter(part => part.differs).map(part => part.text).join(''));
    expect(marked('resim', 'resmi')).toEqual(['im', 'mi']);
    expect(marked('yarın', 'yarım')).toEqual(['n', 'm']);
    expect(marked('kasa', 'masa')).toEqual(['k', 'm']);
    expect(markDifference('kasa', 'masa')[0].map(part => part.text).join('')).toBe('kasa');
  });
});
