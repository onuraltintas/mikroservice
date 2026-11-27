import { Injectable, signal } from '@angular/core';

export type ToastTone = 'success' | 'error' | 'warning' | 'info';

export interface ToastMessage {
  readonly id: number;
  readonly tone: ToastTone;
  readonly text: string;
}

@Injectable({ providedIn: 'root' })
export class ToastService {
  private nextId = 1;
  readonly items = signal<ToastMessage[]>([]);

  show(tone: ToastTone, text: string, durationMs = 4200): void {
    const id = this.nextId++;
    this.items.update(list => [...list, { id, tone, text }]);
    if (durationMs > 0) {
      setTimeout(() => this.dismiss(id), durationMs);
    }
  }

  dismiss(id: number): void {
    this.items.update(list => list.filter(x => x.id !== id));
  }
}
