import { Component, input, ChangeDetectionStrategy } from '@angular/core';
import { LucideDynamicIcon } from '@lucide/angular';

@Component({
  selector: 'app-page-header',
  imports: [LucideDynamicIcon],
  host: { class: 'block' },
  changeDetection: ChangeDetectionStrategy.Eager,
  template: `
    <div class="flex flex-wrap items-center gap-4" [class]="module()">
      @if (icon()) { <span class="icon-tile"><svg [lucideIcon]="icon()!"></svg></span> }
      <div class="flex-1 min-w-[12rem]">
        <h1>{{ title() }}</h1>
        @if (subtitle()) { <p class="muted mt-1">{{ subtitle() }}</p> }
      </div>
      <div class="row"><ng-content /></div>
    </div>
  `
})
export class PageHeaderComponent {
  readonly title = input.required<string>();
  readonly subtitle = input<string | null>(null);
  readonly icon = input<string | null>(null);
  readonly module = input('m-finance');
}
