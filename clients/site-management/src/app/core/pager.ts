import { signal } from '@angular/core';
import { Observable } from 'rxjs';

/** 18.12.2026: a list read page by page ("Daha fazla göster") instead of stopping at a fixed number of rows. */
export class Pager<T> {
  readonly items = signal<T[]>([]);
  readonly loading = signal(false);
  readonly loaded = signal(false);
  /** A full page came back, so there may be more. */
  readonly more = signal(false);
  private run = 0;

  constructor(private readonly fetch: (skip: number, take: number) => Observable<T[]>, readonly size = 50) {}

  /** Reads the first page again (after a filter changes or a row is added). */
  reload(): void { this.read(0); }
  next(): void { if (!this.loading()) this.read(this.items().length); }

  private read(skip: number): void {
    const run = ++this.run;
    this.loading.set(true);
    this.fetch(skip, this.size).subscribe({
      next: list => {
        if (run !== this.run) return;
        this.items.set(skip ? [...this.items(), ...list] : list);
        this.more.set(list.length === this.size);
        this.loading.set(false); this.loaded.set(true);
      },
      error: () => { if (run === this.run) { this.loading.set(false); this.loaded.set(true); } }
    });
  }
}
