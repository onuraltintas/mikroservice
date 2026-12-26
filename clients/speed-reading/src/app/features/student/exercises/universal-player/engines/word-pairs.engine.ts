/**
 * Kelime Çiftleri (word pairs) — karar 26.12.2026.
 *
 * Her kartta iki kelime vardır; öğrenci iki kelimesi farklı olan kartlara dokunur. Oyun kısa turlardan oluşur ve
 * tur sonu ekranında süre durur. Kayıtlı oturumda kartları, süreyi ve puanı sunucu tutar. Dokunuş ekranda hemen
 * işaretlenir ve sunucuya sırayla gönderilir. Önizlemede kartlar tarayıcıda dağıtılır ve sonuç kaydedilmez.
 */

import { BaseEngine, EngineCallbacks, EngineConfig, EngineResult, EngineState } from './base-engine.interface';
import { caseInsensitiveField, recordOrEmpty } from './reading-pacer-safety';

export interface LetterPart { text: string; differs: boolean; }
export interface ReviewPair { first: LetterPart[]; second: LetterPart[]; found: boolean; }
export interface WordPairRoundCard { index: number; first: string; second: string; }

interface WordCard { first: string; second: string; }

/** Splits both words into equal and differing parts; the differing part lies between the shared start and end. */
export function markDifference(a: string, b: string): [LetterPart[], LetterPart[]] {
    const shortest = Math.min(a.length, b.length);
    let start = 0, end = 0;
    while (start < shortest && a[start] === b[start]) start++;
    while (end < shortest - start && a[a.length - 1 - end] === b[b.length - 1 - end]) end++;
    const split = (word: string): LetterPart[] => [
        { text: word.slice(0, start), differs: false },
        { text: word.slice(start, word.length - end), differs: true },
        { text: word.slice(word.length - end), differs: false }
    ].filter(part => part.text.length > 0);
    return [split(a), split(b)];
}

export class WordPairsEngine implements BaseEngine {
    readonly engineType = 'word_pairs';
    readonly displayName = 'Kelime Çiftleri';

    state: EngineState = WordPairsEngine.initialState(0);

    private callbacks: EngineCallbacks | null = null;
    private cards: WordCard[] = [];
    private cardsPerRound = 0;
    private timeLimitMs = 60_000;
    private round = 0;
    private inReview = false;
    /** The last round is over or the time is up; only the server's answer is awaited. */
    private finishing = false;
    private hits = new Set<number>();
    private falseTaps = new Set<number>();
    private serverAuthoritative = false;
    /** Actions the server has not confirmed yet; only the first one is on its way. */
    private outbox: any[] = [];
    private sendFailed = false;
    /** The server is paused too, so the next action waits for the resume. */
    private heldByPause = false;
    private timer: ReturnType<typeof setInterval> | null = null;
    private lastTick = 0;
    private serverScore: number | null = null;
    private serverAccuracy: number | null = null;

    private static initialState(totalSteps: number): EngineState {
        return { isRunning: false, isPaused: false, isCompleted: false, currentStep: 0, totalSteps,
            score: 0, accuracy: 0, timeElapsed: 0, errors: 0 };
    }

    initialize(config: EngineConfig, callbacks: EngineCallbacks): void {
        this.stopTimer();
        this.callbacks = callbacks;
        const root = recordOrEmpty(config);
        const nested = recordOrEmpty(caseInsensitiveField(root, 'engineConfig'));
        const sessionData = recordOrEmpty(caseInsensitiveField(root, 'sessionData'));
        const read = (name: string) => caseInsensitiveField(sessionData, name) ?? caseInsensitiveField(root, name);
        this.serverAuthoritative = root['serverAuthoritative'] === true;

        const serverCards = read('wordPairsCards');
        if (Array.isArray(serverCards)) {
            this.cards = serverCards.slice(0, 80).map(card => ({ first: String(card?.first ?? ''), second: String(card?.second ?? '') }));
            this.cardsPerRound = Number(read('wordPairsCardsPerRound') ?? nested['cardsPerRound'] ?? 0);
        } else {
            this.cards = this.serverAuthoritative ? [] : WordPairsEngine.createLayout(nested);
            this.cardsPerRound = Number(nested['cardsPerRound'] ?? 0);
        }
        const seconds = Number(read('timeLimitSeconds') ?? nested['timeLimit'] ?? 60);
        this.timeLimitMs = Number.isFinite(seconds) && seconds > 0 ? Math.min(600, seconds) * 1000 : 60_000;
        this.resetProgress();
    }

    start(): void {
        if (this.state.isRunning || this.state.isCompleted) return;
        if (!this.cards.length || !Number.isInteger(this.cardsPerRound) || this.cardsPerRound < 1
            || this.cards.length % this.cardsPerRound !== 0 || this.cards.some(card => !card.first || !card.second)
            || this.getTargetCount() === 0) {
            this.callbacks?.onError?.('Kelime çiftleri içeriği eksik veya tutarsız. Lütfen egzersizi yeniden aç.');
            return;
        }
        this.state.isRunning = true;
        this.startTimer();
        this.callbacks?.onStart?.();
        this.callbacks?.onStateChange?.(this.state);
        this.submit('word_pairs_start');
    }

    pause(): void {
        if (!this.state.isRunning || this.state.isPaused || !this.canPause()) return;
        this.updateElapsed();
        this.state.isPaused = true;
        this.stopTimer();
        this.callbacks?.onPause?.();
        this.callbacks?.onStateChange?.(this.state);
    }

    resume(): void {
        if (!this.state.isRunning || !this.state.isPaused) return;
        this.state.isPaused = false;
        // Taps held back during the pause, and one that could not be sent before it, go out now.
        const held = this.sendFailed || this.heldByPause;
        this.sendFailed = this.heldByPause = false;
        this.startTimer();
        if (held) this.sendNext();
        this.callbacks?.onResume?.();
        this.callbacks?.onStateChange?.(this.state);
    }

    stop(): void {
        this.destroy();
        this.callbacks?.onStateChange?.(this.state);
    }

    reset(): void {
        this.stopTimer();
        this.resetProgress();
        this.callbacks?.onStateChange?.(this.state);
    }

    destroy(): void {
        this.stopTimer();
        this.state.isRunning = false;
        this.state.isPaused = false;
        this.outbox = [];
        this.sendFailed = false;
    }

    handleInput(input: any): void {
        if (!this.isRoundOpen() || input?.type !== 'tap' || !Number.isInteger(input.index)) return;
        const index = input.index as number;
        const start = this.round * this.cardsPerRound;
        if (index < start || index >= start + this.cardsPerRound || this.hits.has(index) || this.falseTaps.has(index)) return;
        const correct = this.isDifferent(this.cards[index]);
        (correct ? this.hits : this.falseTaps).add(index);
        this.syncState();
        this.callbacks?.onStepComplete?.(this.hits.size, correct);
        this.submit('word_pairs_tap', index);
        if (this.getFoundInRound() === this.getDifferentPerRound()) this.closeRound();
        this.callbacks?.onStateChange?.(this.state);
    }

    /** "Turu bitir": the student sees no more different pairs. */
    endRound(): void {
        if (!this.isRoundOpen()) return;
        this.submit('word_pairs_end_round');
        this.closeRound();
        this.callbacks?.onStateChange?.(this.state);
    }

    nextRound(): void {
        if (!this.state.isRunning || !this.inReview) return;
        this.inReview = false;
        this.round++;
        this.submit('word_pairs_next_round');
        this.startTimer();
        this.callbacks?.onStateChange?.(this.state);
    }

    /** Ends the exercise when the clock runs out; what was found so far is scored. */
    forceComplete(): void {
        if (!this.state.isRunning || this.state.isPaused || this.state.isCompleted || this.finishing) return;
        this.finishing = true;
        this.stopTimer();
        if (this.serverAuthoritative) this.submit('word_pairs_finish');
        else this.complete();
    }

    reconcileServerResponse(action: any, response: any): void {
        if (action !== this.outbox[0] || !this.state.isRunning || this.state.isCompleted) return;
        if (!response?.isValid || !response.feedbackData) {
            if (this.sendFailed) return;
            this.sendFailed = true;
            this.callbacks?.onError?.(response?.message || 'Dokunuşun kaydedilemedi. Lütfen tekrar dene.');
            this.callbacks?.onStateChange?.(this.state);
            return;
        }
        this.outbox.shift();
        const data = response.feedbackData;
        if (typeof data.score === 'number') this.serverScore = data.score;
        if (typeof data.accuracy === 'number') this.serverAccuracy = data.accuracy;
        this.updateElapsed();
        // Until every tap is confirmed the server is behind the screen, so its marks are taken only at the end.
        if (!this.outbox.length || response.isCompleted) {
            this.hits = new Set((Array.isArray(data.hits) ? data.hits : []).filter(Number.isInteger));
            this.falseTaps = new Set((Array.isArray(data.falseTaps) ? data.falseTaps : []).filter(Number.isInteger));
            // The answer is older than the screen; the server's time counts only when it is ahead.
            if (typeof data.timeElapsed === 'number')
                this.state.timeElapsed = response.isCompleted ? data.timeElapsed : Math.max(this.state.timeElapsed, data.timeElapsed);
        }
        this.syncState();
        if (response.isCompleted) { this.complete(); return; }
        this.sendNext();
        this.callbacks?.onStateChange?.(this.state);
    }

    retryServerAction(): void {
        if (!this.sendFailed || !this.state.isRunning || this.state.isPaused) return;
        this.sendFailed = false;
        this.sendNext();
    }

    // Template helpers
    getRoundCards(): WordPairRoundCard[] {
        return this.indexesOfRound(this.round).map(index => ({ index, ...this.cards[index] }));
    }
    getRound(): number { return this.round + 1; }
    getRoundCount(): number { return this.cardsPerRound > 0 ? this.cards.length / this.cardsPerRound : 0; }
    getFoundInRound(): number { return this.indexesOfRound(this.round).filter(index => this.hits.has(index)).length; }
    getDifferentPerRound(): number {
        return this.indexesOfRound(this.round).filter(index => this.isDifferent(this.cards[index])).length;
    }
    getTargetCount(): number { return this.cards.filter(card => this.isDifferent(card)).length; }
    getFalseTapCount(): number { return this.falseTaps.size; }
    getColumns(): number { return 4; }
    isHit(index: number): boolean { return this.hits.has(index); }
    isFalseTap(index: number): boolean { return this.falseTaps.has(index); }
    isInReview(): boolean { return this.inReview; }
    isFinishing(): boolean { return this.finishing; }
    getReviewPairs(): ReviewPair[] { return this.reviewOf(this.indexesOfRound(this.round)); }
    /** Missed pairs of the opened rounds; cards the student never saw are not revealed. */
    getMissedPairs(): ReviewPair[] {
        return this.reviewOf(this.cards.map((_, index) => index).slice(0, (this.round + 1) * this.cardsPerRound))
            .filter(pair => !pair.found);
    }
    isAwaitingServer(): boolean { return this.outbox.length > 0; }
    hasFailedAction(): boolean { return this.sendFailed; }
    canPause(): boolean { return !this.inReview && !this.finishing; }
    getRemainingSeconds(): number { return Math.max(0, Math.ceil((this.timeLimitMs - this.state.timeElapsed) / 1000)); }
    getTimeLimitSeconds(): number { return Math.round(this.timeLimitMs / 1000); }

    private isRoundOpen(): boolean {
        return this.state.isRunning && !this.state.isPaused && !this.state.isCompleted && !this.inReview && !this.finishing;
    }

    private isDifferent(card: WordCard): boolean { return card.first !== card.second; }

    private indexesOfRound(round: number): number[] {
        return Array.from({ length: this.cardsPerRound }, (_, offset) => round * this.cardsPerRound + offset)
            .filter(index => index < this.cards.length);
    }

    private reviewOf(indexes: number[]): ReviewPair[] {
        return indexes.filter(index => this.isDifferent(this.cards[index])).map(index => {
            const [first, second] = markDifference(this.cards[index].first, this.cards[index].second);
            return { first, second, found: this.hits.has(index) };
        });
    }

    private closeRound(): void {
        this.updateElapsed();
        this.stopTimer();
        if (this.round + 1 < this.getRoundCount()) { this.inReview = true; return; }
        this.finishing = true;
        if (!this.serverAuthoritative) this.complete();
    }

    private complete(): void {
        if (this.state.isCompleted) return;
        this.stopTimer();
        this.outbox = [];
        this.sendFailed = false;
        this.inReview = false;
        this.syncState();
        const targets = this.getTargetCount(), found = this.hits.size, falseTaps = this.falseTaps.size;
        const round2 = (value: number) => Math.round(value * 100) / 100;
        this.state.score = this.serverScore ?? round2(Math.max(0, 100 * found / targets - falseTaps * 5));
        this.state.accuracy = this.serverAccuracy ?? round2(100 * found / (targets + falseTaps));
        this.state.isRunning = false;
        this.state.isCompleted = true;
        const result: EngineResult = {
            score: this.state.score, accuracy: this.state.accuracy, totalTime: this.state.timeElapsed,
            totalSteps: targets, completedSteps: found, errors: falseTaps,
            details: { measurementKind: 'word_pairs', found, missed: Math.max(0, targets - found), falseTaps, totalTargets: targets }
        };
        this.callbacks?.onComplete?.(result);
        this.callbacks?.onStateChange?.(this.state);
    }

    private resetProgress(): void {
        this.round = 0; this.inReview = false; this.finishing = false;
        this.hits = new Set(); this.falseTaps = new Set();
        this.outbox = []; this.sendFailed = false; this.heldByPause = false;
        this.serverScore = null; this.serverAccuracy = null;
        this.state = WordPairsEngine.initialState(this.getTargetCount());
    }

    private syncState(): void {
        this.state.currentStep = this.hits.size;
        this.state.errors = this.falseTaps.size;
        this.state.targetCount = this.hits.size;
        this.state.remainingSeconds = this.getRemainingSeconds();
        this.state.isLastTenSeconds = this.state.remainingSeconds <= 10;
    }

    private submit(action: string, index?: number): void {
        if (!this.serverAuthoritative) return;
        this.updateElapsed();
        this.outbox.push({ action, index, elapsedMs: Math.round(this.state.timeElapsed), timestamp: new Date(), actionId: crypto.randomUUID() });
        if (this.outbox.length === 1) this.sendNext();
    }

    private sendNext(): void {
        if (this.state.isPaused) { this.heldByPause = this.outbox.length > 0; return; }
        if (this.outbox.length && !this.sendFailed) this.callbacks?.onAction?.(this.outbox[0]);
    }

    private startTimer(): void {
        if (this.timer) return;
        this.lastTick = Date.now();
        this.timer = setInterval(() => {
            this.updateElapsed();
            this.syncState();
            this.callbacks?.onStateChange?.(this.state);
            if (this.state.timeElapsed >= this.timeLimitMs) this.forceComplete();
        }, 250);
    }

    private stopTimer(): void {
        if (this.timer) { clearInterval(this.timer); this.timer = null; }
    }

    private updateElapsed(): void {
        if (!this.timer) return;
        const now = Date.now();
        this.state.timeElapsed = Math.min(this.timeLimitMs, this.state.timeElapsed + Math.max(0, now - this.lastTick));
        this.lastTick = now;
    }

    private static createLayout(config: Record<string, any>): WordCard[] {
        const pairs: [string, string][] = (Array.isArray(config['pairs']) ? config['pairs'] : [])
            .filter((pair: unknown) => Array.isArray(pair) && pair.length === 2 && pair.every(word => typeof word === 'string' && word));
        const number = (name: string) => Number.isInteger(config[name]) ? config[name] as number : 0;
        const rounds = number('rounds'), perRound = number('cardsPerRound'), different = number('differentPerRound');
        const equal = perRound - different;
        if (rounds < 1 || different < 1 || equal < different || pairs.length < rounds * different + Math.ceil(rounds * equal / 2)) return [];
        const shuffled = WordPairsEngine.shuffle(pairs);
        const spareWords = WordPairsEngine.shuffle(shuffled.slice(rounds * different).flat());
        return Array.from({ length: rounds }, (_, round) => {
            const differentCards = shuffled.slice(round * different, (round + 1) * different)
                .map(pair => Math.random() < 0.5 ? { first: pair[0], second: pair[1] } : { first: pair[1], second: pair[0] });
            const equalCards = spareWords.slice(round * equal, (round + 1) * equal).map(word => ({ first: word, second: word }));
            const positions = WordPairsEngine.spreadPositions(perRound, different);
            return Array.from({ length: perRound }, (_, index) => (positions.has(index) ? differentCards : equalCards).shift()!);
        }).flat();
    }

    /** Same rule as the server's SpreadPositions: never one right after another, at most one pair below each other. */
    private static spreadPositions(cards: number, different: number): Set<number> {
        let best = new Set<number>(), fewest = Infinity;
        for (let attempt = 0; attempt < 40 && fewest > 1; attempt++) {
            const row = WordPairsEngine.shuffle(Array.from({ length: cards - different + 1 }, (_, index) => index));
            const positions = new Set(row.slice(0, different).sort((left, right) => left - right).map((place, index) => place + index));
            const stacked = [...positions].reduce((sum, place) => sum + Number(positions.has(place + 2)) + Number(positions.has(place + 4)), 0);
            if (stacked < fewest) { fewest = stacked; best = positions; }
        }
        return best;
    }

    private static shuffle<T>(values: T[]): T[] {
        const result = [...values];
        for (let index = result.length - 1; index > 0; index--) {
            const swap = Math.floor(Math.random() * (index + 1));
            [result[index], result[swap]] = [result[swap], result[index]];
        }
        return result;
    }
}
