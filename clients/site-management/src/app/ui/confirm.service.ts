import { Injectable, signal } from '@angular/core';

export interface ConfirmRequest {
  title: string; text?: string; confirmText?: string; danger?: boolean;
  /** Ask for a reason (required when set). */
  reasonLabel?: string;
}

/** One confirmation dialog for the whole app (rendered by the root component). */
@Injectable({ providedIn: 'root' })
export class ConfirmService {
  readonly current = signal<(ConfirmRequest & { resolve: (r: { ok: boolean; reason: string }) => void }) | null>(null);

  ask(req: ConfirmRequest): Promise<{ ok: boolean; reason: string }> {
    return new Promise(resolve => this.current.set({ ...req, resolve }));
  }

  close(ok: boolean, reason = ''): void {
    const c = this.current();
    this.current.set(null);
    c?.resolve({ ok, reason });
  }
}
