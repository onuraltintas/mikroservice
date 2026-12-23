import { Component, computed, input, output, ChangeDetectionStrategy } from '@angular/core';

/** A page of a list as the services return it. */
export interface Paged<T> { items: T[]; total: number; page: number; pageSize: number }

/** "21–40 / 135 kayıt" with Önceki and Sonraki; the buttons show only when there is more than one page. */
@Component({
  selector: 'staff-pager', standalone: true,
  template: `@if (total() > 0) {
    <nav class="pg" [attr.aria-label]="label() + ' sayfaları'">
      @if (pages() > 1) { <button type="button" [disabled]="page() <= 1" (click)="go.emit(page() - 1)">Önceki</button> }
      <span role="status">{{ from() }}–{{ to() }} / {{ total() }} kayıt@if (pages() > 1) {, sayfa {{ page() }} / {{ pages() }}}</span>
      @if (pages() > 1) { <button type="button" [disabled]="page() >= pages()" (click)="go.emit(page() + 1)">Sonraki</button> }
    </nav>
  }`,
  changeDetection: ChangeDetectionStrategy.Eager,
  styles: [`.pg{display:flex;flex-wrap:wrap;gap:12px;align-items:center;justify-content:flex-end;margin-top:8px;color:var(--ds-muted)}
    button{font:inherit;min-height:44px;padding:8px 14px;border:1px solid var(--ds-field);border-radius:8px;background:var(--ds-surface);color:var(--ds-text);cursor:pointer}
    button:disabled{opacity:.5;cursor:default}`]
})
export class PagerComponent {
  readonly page = input(1);
  readonly pageSize = input(20);
  readonly total = input(0);
  readonly label = input('Liste');
  readonly go = output<number>();
  readonly pages = computed(() => Math.max(1, Math.ceil(this.total() / this.pageSize())));
  readonly from = computed(() => (this.page() - 1) * this.pageSize() + 1);
  readonly to = computed(() => Math.min(this.total(), this.page() * this.pageSize()));
}

/** Runs the search a moment after the user stops typing. */
export class Debounce {
  private timer: ReturnType<typeof setTimeout> | undefined;
  run(action: () => void, ms = 300): void { clearTimeout(this.timer); this.timer = setTimeout(action, ms); }
}
