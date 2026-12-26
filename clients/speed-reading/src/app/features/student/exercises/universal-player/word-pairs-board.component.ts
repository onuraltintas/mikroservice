import { ChangeDetectionStrategy, Component, ElementRef, EventEmitter, Input, Output, ViewChild, inject } from '@angular/core';
import { ReviewPair, WordPairRoundCard, WordPairsEngine } from './engines/word-pairs.engine';

/** Different pairs with their differing letters marked; used between rounds and on the result screen. */
@Component({
  selector: 'app-word-pairs-list',
  standalone: true,
  changeDetection: ChangeDetectionStrategy.Eager,
  template: `
    <ul class="word-pairs-list">
      @for (pair of pairs; track $index) {
        <li [class.is-missed]="!pair.found">
          <span class="word-pairs-list__words">
            <span>@for (part of pair.first; track $index) {@if (part.differs) {<mark>{{ part.text }}</mark>} @else {{{ part.text }}}}</span>
            <span>@for (part of pair.second; track $index) {@if (part.differs) {<mark>{{ part.text }}</mark>} @else {{{ part.text }}}}</span>
          </span>
          @if (showVerdict) {
            <span class="word-pairs-list__verdict">
              <span class="material-icons" aria-hidden="true">{{ pair.found ? 'check' : 'visibility_off' }}</span>
              {{ pair.found ? 'Buldun' : 'Kaçırdın' }}
            </span>
          }
        </li>
      }
    </ul>`,
  styles: [`
    .word-pairs-list { display: grid; gap: 8px; margin: 0; padding: 0; list-style: none; }
    li { display: flex; flex-wrap: wrap; align-items: center; justify-content: space-between; gap: 4px 16px;
      padding: 10px 14px; border: 1px solid var(--sp-border, var(--ui-border)); border-radius: 12px; }
    .word-pairs-list__words { display: flex; flex-wrap: wrap; gap: 4px 20px; font-size: 1.15rem; }
    mark { padding: 0 1px; border-radius: 3px; background: var(--sp-warning-light, var(--ui-surface-muted));
      color: inherit; font-weight: 700; text-decoration: underline; text-underline-offset: 4px; }
    .word-pairs-list__verdict { display: inline-flex; align-items: center; gap: 4px; font-weight: 600;
      color: var(--sp-success, var(--ui-success)); }
    .is-missed .word-pairs-list__verdict { color: var(--sp-danger, var(--ui-danger)); }
    .material-icons { font-size: 18px; }
  `]
})
export class WordPairsListComponent {
  @Input({ required: true }) pairs: ReviewPair[] = [];
  @Input() showVerdict = true;
}

/** The cards of the open round, or the review of the round that has just ended. */
@Component({
  selector: 'app-word-pairs-board',
  standalone: true,
  imports: [WordPairsListComponent],
  changeDetection: ChangeDetectionStrategy.Eager,
  template: `
    @if (engine.isInReview()) {
      <section class="word-pairs-review">
        <h2 #reviewHeading tabindex="-1">Bu turdaki farklı çiftler</h2>
        <p>Süre durdu. Hazır olunca devam et.</p>
        <app-word-pairs-list [pairs]="engine.getReviewPairs()" />
        <div class="word-pairs-actions">
          <button type="button" class="ep-btn ep-btn--primary" (click)="nextRound()">Sonraki tur</button>
        </div>
      </section>
    } @else {
      <div #grid class="word-pairs-grid" [class.paused]="paused" [class.has-long-words]="hasLongWords()" role="group" aria-label="Kelime çiftleri"
        [style.--word-pairs-columns]="engine.getColumns()" (keydown)="moveFocus($event)">
        @for (card of engine.getRoundCards(); track card.index; let position = $index) {
          <button type="button" class="word-pair-card" [class.is-hit]="engine.isHit(card.index)"
            [class.is-wrong]="engine.isFalseTap(card.index)" [attr.aria-label]="label(card)"
            [attr.aria-disabled]="paused || engine.isHit(card.index) || engine.isFalseTap(card.index)"
            [tabIndex]="position === focused ? 0 : -1" (focus)="focused = position" (click)="tap(card)">
            <span>{{ card.first }}</span><span>{{ card.second }}</span>
            @if (engine.isHit(card.index)) { <span class="material-icons" aria-hidden="true">check</span> }
            @if (engine.isFalseTap(card.index)) { <span class="material-icons" aria-hidden="true">close</span> }
          </button>
        }
      </div>
      <p class="word-pairs-feedback" role="status" [class.is-wrong]="lastCorrect === false">
        {{ lastCorrect === null ? '' : lastCorrect ? 'Doğru, bu iki kelime farklı.' : 'Bu iki kelime aynı.' }}
      </p>
      <div class="word-pairs-actions">
        <button type="button" class="ep-btn ep-btn--ghost" [disabled]="paused || engine.isFinishing()"
          (click)="endRound()">Turu bitir</button>
      </div>
    }`,
  styles: [`
    .word-pairs-grid { display: grid; grid-template-columns: repeat(var(--word-pairs-columns, 4), minmax(0, 1fr)); gap: 10px; user-select: none; }
    .word-pairs-grid.has-long-words { grid-template-columns: repeat(2, minmax(0, 1fr)); }
    .word-pairs-grid.paused { filter: blur(6px); pointer-events: none; }
    .word-pair-card { position: relative; display: flex; align-items: center; justify-content: space-evenly; gap: 0.45em; min-width: 0;
      min-height: 64px; padding: 10px 6px; border: 1px solid var(--sp-border-strong, var(--ui-border)); border-radius: 14px;
      background: var(--sp-surface, var(--ui-surface)); color: var(--sp-text-1, var(--ui-text)); font-family: inherit;
      font-size: clamp(0.95rem, 1.6vw, 1.2rem); line-height: 1.3; white-space: nowrap; cursor: pointer; }
    .word-pair-card:hover { background: var(--sp-surface-3, var(--ui-surface-muted)); }
    .word-pair-card:focus-visible { outline: 3px solid var(--sp-primary, var(--ui-brand)); outline-offset: 2px; }
    .word-pair-card[aria-disabled=true] { cursor: default; }
    .word-pair-card .material-icons { position: absolute; top: 3px; right: 5px; font-size: 18px; }
    .word-pair-card.is-hit { border-color: var(--sp-success, var(--ui-success)); background: var(--sp-success-light, var(--ui-surface)); }
    .word-pair-card.is-hit .material-icons { color: var(--sp-success, var(--ui-success)); }
    .word-pair-card.is-wrong { border-color: var(--sp-danger, var(--ui-danger)); background: var(--sp-danger-light, var(--ui-surface)); }
    .word-pair-card.is-wrong .material-icons { color: var(--sp-danger, var(--ui-danger)); }
    .word-pairs-feedback { min-height: 1.5em; margin: 10px 0 0; font-weight: 600; color: var(--sp-success, var(--ui-success)); }
    .word-pairs-feedback.is-wrong { color: var(--sp-danger, var(--ui-danger)); }
    .word-pairs-actions { display: flex; justify-content: flex-end; margin-top: 12px; }
    .word-pairs-actions .ep-btn { min-height: 44px; padding: 8px 20px; font-weight: 600; cursor: pointer; }
    .word-pairs-actions .ep-btn:disabled { opacity: 0.55; cursor: default; }
    .word-pairs-review h2 { margin: 0; font-size: 1.25rem; }
    .word-pairs-review h2:focus { outline: none; }
    .word-pairs-review p { margin: 4px 0 14px; color: var(--sp-text-2, var(--ui-text-muted)); }
    @media (max-width: 767px) {
      .word-pairs-grid { grid-template-columns: repeat(2, minmax(0, 1fr)); gap: 8px; }
    }
    @media (max-width: 600px) {
      .word-pairs-grid.has-long-words { grid-template-columns: minmax(0, 1fr); }
      .word-pair-card { padding: 10px 2px; font-size: clamp(0.72rem, 3.6vw, 1rem); }
    }
  `]
})
export class WordPairsBoardComponent {
  private readonly host = inject<ElementRef<HTMLElement>>(ElementRef);

  @Input({ required: true }) engine!: WordPairsEngine;
  @Input() paused = false;
  @Output() changed = new EventEmitter<void>();

  focused = 0;
  lastCorrect: boolean | null = null;
  private focusFirstCard = false;

  /** Moves the screen and the reader to the review as soon as it opens. */
  @ViewChild('reviewHeading') set reviewHeading(heading: ElementRef<HTMLElement> | undefined) {
    heading?.nativeElement.focus();
  }

  /** The button that opened the round is gone, so the focus goes on to its first card. */
  @ViewChild('grid') set grid(grid: ElementRef<HTMLElement> | undefined) {
    if (!grid || !this.focusFirstCard) return;
    this.focusFirstCard = false;
    grid.nativeElement.querySelector<HTMLButtonElement>('.word-pair-card')?.focus();
  }

  /** Two such words do not fit side by side in a narrow card, so the grid gets fewer columns. */
  hasLongWords(): boolean {
    return this.engine.getRoundCards().some(card => Math.max(card.first.length, card.second.length) > 9);
  }

  label(card: WordPairRoundCard): string {
    const verdict = this.engine.isHit(card.index) ? ': doğru' : this.engine.isFalseTap(card.index) ? ': yanlış' : '';
    return `${card.first}, ${card.second}${verdict}`;
  }

  tap(card: WordPairRoundCard): void {
    if (this.paused || this.engine.isHit(card.index) || this.engine.isFalseTap(card.index)) return;
    this.engine.handleInput({ type: 'tap', index: card.index });
    if (this.engine.isHit(card.index)) this.lastCorrect = true;
    else if (this.engine.isFalseTap(card.index)) this.lastCorrect = false;
    this.changed.emit();
  }

  endRound(): void {
    this.engine.endRound();
    this.changed.emit();
  }

  nextRound(): void {
    this.focused = 0;
    this.lastCorrect = null;
    this.focusFirstCard = true;
    this.engine.nextRound();
    this.changed.emit();
  }

  moveFocus(event: KeyboardEvent): void {
    const cards = [...this.host.nativeElement.querySelectorAll<HTMLButtonElement>('.word-pair-card')];
    const firstRow = cards.filter(card => card.offsetTop === cards[0].offsetTop).length;
    const step = { ArrowRight: 1, ArrowLeft: -1, ArrowDown: firstRow, ArrowUp: -firstRow }[event.key];
    if (!step) return;
    event.preventDefault();
    cards[this.focused + step]?.focus();
  }
}
