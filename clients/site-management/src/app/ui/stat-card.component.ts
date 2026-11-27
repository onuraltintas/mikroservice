import { Component, input } from '@angular/core';
import { RouterLink } from '@angular/router';
import { LucideDynamicIcon } from '@lucide/angular';

@Component({
  selector: 'app-stat',
  imports: [LucideDynamicIcon, RouterLink],
  template: `
    @if (link()) {
      <a [routerLink]="link()" class="card card-pad card-hover card-accent flex items-start gap-4 no-underline" [class]="module()" style="text-decoration:none;color:inherit">
        <span class="icon-tile"><svg [lucideIcon]="icon()"></svg></span>
        <div class="min-w-0">
          <p class="text-sm muted font-semibold">{{ label() }}</p>
          <p class="font-display num text-2xl font-extrabold mt-0.5" [style.color]="tone() ? 'var(--c-' + tone() + ')' : null">{{ value() }}</p>
          @if (hint()) { <p class="text-xs muted mt-1">{{ hint() }}</p> }
        </div>
      </a>
    } @else {
      <div class="card card-pad card-accent flex items-start gap-4" [class]="module()">
        <span class="icon-tile"><svg [lucideIcon]="icon()"></svg></span>
        <div class="min-w-0">
          <p class="text-sm muted font-semibold">{{ label() }}</p>
          <p class="font-display num text-2xl font-extrabold mt-0.5" [style.color]="tone() ? 'var(--c-' + tone() + ')' : null">{{ value() }}</p>
          @if (hint()) { <p class="text-xs muted mt-1">{{ hint() }}</p> }
        </div>
      </div>
    }
  `
})
export class StatCardComponent {
  readonly label = input.required<string>();
  readonly value = input.required<string>();
  readonly hint = input<string | null>(null);
  readonly icon = input('wallet');
  readonly module = input('m-finance');
  readonly tone = input<'success' | 'danger' | 'warning' | null>(null);
  readonly link = input<string | null>(null);
}
