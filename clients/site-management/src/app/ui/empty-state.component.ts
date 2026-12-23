import { Component, input, ChangeDetectionStrategy } from '@angular/core';
import { LucideDynamicIcon } from '@lucide/angular';

@Component({
  selector: 'app-empty',
  imports: [LucideDynamicIcon],
  changeDetection: ChangeDetectionStrategy.Eager,
  template: `
    <div class="flex flex-col items-center text-center gap-3 py-10 px-4" [class]="module()">
      <span class="icon-tile" style="width:3.5rem;height:3.5rem;border-radius:18px;animation:pop var(--d-slow) var(--ease) both"><svg [lucideIcon]="icon()"></svg></span>
      <h3>{{ title() }}</h3>
      @if (text()) { <p class="muted max-w-md text-sm">{{ text() }}</p> }
      <div class="row justify-center mt-1"><ng-content /></div>
    </div>
  `
})
export class EmptyStateComponent {
  readonly title = input.required<string>();
  readonly text = input<string | null>(null);
  readonly icon = input('inbox');
  readonly module = input('m-finance');
}
