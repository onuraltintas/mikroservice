import { Injectable, signal } from '@angular/core';

export type ToastTone = 'success' | 'error' | 'warning' | 'info';
export interface ToastMessage { readonly id: number; readonly tone: ToastTone; readonly text: string; }

@Injectable({ providedIn: 'root' })
export class ToastService {
  private nextId = 1;
  readonly items = signal<ToastMessage[]>([]);
  /**
   * 07.12.2026: open modal dialogs, newest last. A modal <dialog> makes the rest of the page inert, so a toast outside it
   * can be seen but not closed; while one is open the newest dialog shows the toasts itself.
   */
  readonly dialogs = signal<number[]>([]);
  dialogOpened(id: number): void { this.dialogs.update(list => [...list.filter(x => x !== id), id]); }
  dialogClosed(id: number): void { this.dialogs.update(list => list.filter(x => x !== id)); }

  show(tone: ToastTone, text: string, durationMs = 4500): void {
    const id = this.nextId++;
    this.items.update(list => [...list.slice(-3), { id, tone, text }]);
    if (durationMs > 0) setTimeout(() => this.dismiss(id), durationMs);
  }
  success(text: string): void { this.show('success', text); }
  error(text: string): void { this.show('error', text, 7000); }
  info(text: string): void { this.show('info', text); }
  dismiss(id: number): void { this.items.update(list => list.filter(x => x.id !== id)); }
}
