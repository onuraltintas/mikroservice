import { Component, input, ChangeDetectionStrategy } from '@angular/core';
import { RouterLink } from '@angular/router';
import { LucideDynamicIcon } from '@lucide/angular';

@Component({
  selector: 'app-stat',
  imports: [LucideDynamicIcon, RouterLink],
  // 15.12.2026: big amounts (₺2.657.004,35) stay on one line and shrink with the card, so every card in a row is as tall.
  styles: [`
    :host { display: block; container-type: inline-size; }
    .stat-value { white-space: nowrap; font-size: clamp(1.05rem, 8.6cqi, 1.5rem); line-height: 1.2; overflow: hidden; text-overflow: ellipsis; }
    /* A narrow card gives its width to the amount: the icon goes. */
    @container (max-width: 330px) { .icon-tile { display: none; } }
  `],
  changeDetection: ChangeDetectionStrategy.Eager,
  template: `
    @if (link()) {
      <a [routerLink]="link()" class="card card-pad card-hover card-accent flex items-start gap-4 no-underline h-full" [class]="module()" style="text-decoration:none;color:inherit">
        <span class="icon-tile"><svg [lucideIcon]="icon()"></svg></span>
        <div class="min-w-0 flex-1">
          <p class="text-sm muted font-semibold">{{ label() }}</p>
          <p class="stat-value font-display num font-extrabold mt-0.5" [style.color]="tone() ? 'var(--c-' + tone() + ')' : null" [title]="value()">{{ value() }}</p>
          @if (hint()) { <p class="text-xs mt-1" [class.muted]="!hintTone()" [class.font-bold]="hintTone()" [style.color]="hintTone() ? 'var(--c-' + hintTone() + ')' : null">{{ hint() }}</p> }
        </div>
      </a>
    } @else {
      <div class="card card-pad card-accent flex items-start gap-4 h-full" [class]="module()">
        <span class="icon-tile"><svg [lucideIcon]="icon()"></svg></span>
        <div class="min-w-0 flex-1">
          <p class="text-sm muted font-semibold">{{ label() }}</p>
          <p class="stat-value font-display num font-extrabold mt-0.5" [style.color]="tone() ? 'var(--c-' + tone() + ')' : null" [title]="value()">{{ value() }}</p>
          @if (hint()) { <p class="text-xs mt-1" [class.muted]="!hintTone()" [class.font-bold]="hintTone()" [style.color]="hintTone() ? 'var(--c-' + hintTone() + ')' : null">{{ hint() }}</p> }
        </div>
      </div>
    }
  `
})
export class StatCardComponent {
  readonly label = input.required<string>();
  readonly value = input.required<string>();
  readonly hint = input<string | null>(null);
  readonly hintTone = input<'success' | 'danger' | 'warning' | null>(null);
  readonly icon = input('wallet');
  readonly module = input('m-finance');
  readonly tone = input<'success' | 'danger' | 'warning' | null>(null);
  readonly link = input<string | null>(null);
}
