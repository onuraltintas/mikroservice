import { Component, OnInit, inject, input, signal, ChangeDetectionStrategy } from '@angular/core';
import { RouterLink } from '@angular/router';
import { LucideDynamicIcon } from '@lucide/angular';
import { SessionService, errorText } from '../../core/session.service';

@Component({
  selector: 'app-confirm',
  imports: [RouterLink, LucideDynamicIcon],
  changeDetection: ChangeDetectionStrategy.Eager,
  template: `
    <div class="text-center stack items-center">
      @switch (state()) {
        @case ('busy') { <span class="icon-tile"><svg lucideIcon="refresh-cw" class="animate-spin"></svg></span><h1>Doğrulanıyor…</h1> }
        @case ('ok') {
          <span class="icon-tile" style="width:4rem;height:4rem;border-radius:20px;animation:pop var(--d-slow) var(--ease)"><svg lucideIcon="circle-check"></svg></span>
          <h1>E-postanız doğrulandı</h1><p class="muted">Artık giriş yapabilirsiniz.</p><a routerLink="/giris" class="btn btn-primary">Giriş yap</a>
        }
        @default {
          <span class="icon-tile m-ticket" style="width:4rem;height:4rem;border-radius:20px"><svg lucideIcon="circle-x"></svg></span>
          <h1>Bağlantı geçersiz</h1><p class="muted">{{ error() }}</p><a routerLink="/giris" class="btn btn-secondary">Girişe dön</a>
        }
      }
    </div>
  `
})
export class ConfirmPage implements OnInit {
  private readonly session = inject(SessionService);
  readonly userId = input<string>('');
  readonly token = input<string>('');
  readonly state = signal<'busy' | 'ok' | 'error'>('busy');
  readonly error = signal('');
  ngOnInit(): void {
    if (!this.userId() || !this.token()) { this.state.set('error'); this.error.set('Bağlantı eksik.'); return; }
    this.session.confirmEmail(this.userId(), this.token()).subscribe({
      next: () => this.state.set('ok'),
      error: e => { this.state.set('error'); this.error.set(errorText(e, 'Bağlantının süresi dolmuş olabilir.')); }
    });
  }
}
