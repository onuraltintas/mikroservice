import { Component, inject, signal, ChangeDetectionStrategy } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { LucideDynamicIcon } from '@lucide/angular';
import { SessionService } from '../../core/session.service';

@Component({
  selector: 'app-forgot',
  imports: [FormsModule, RouterLink, LucideDynamicIcon],
  changeDetection: ChangeDetectionStrategy.Eager,
  template: `
    @if (sent()) {
      <div class="text-center stack items-center">
        <span class="icon-tile m-payment" style="width:4rem;height:4rem;border-radius:20px"><svg lucideIcon="mail"></svg></span>
        <h1>Bağlantı gönderildi</h1>
        <p class="muted">Bu adresle bir hesap varsa şifre yenileme bağlantısı birkaç dakika içinde gelecek. Gereksiz klasörünü de kontrol edin.</p>
        <a routerLink="/giris" class="btn btn-secondary">Girişe dön</a>
      </div>
    } @else {
      <h1>Şifrenizi mi unuttunuz?</h1>
      <p class="muted mt-2">E-posta adresinizi yazın; yeni şifre belirlemeniz için bir bağlantı gönderelim.</p>
      <form class="stack mt-7" (ngSubmit)="submit()" #f="ngForm">
        <div class="field"><label for="em">E-posta</label><input id="em" name="em" type="email" class="input" required autocomplete="email" [(ngModel)]="email" /></div>
        <button class="btn btn-primary btn-block" [disabled]="busy() || !f.valid"><svg lucideIcon="send"></svg>Bağlantı gönder</button>
      </form>
      <p class="text-center text-sm mt-6"><a routerLink="/giris" class="font-semibold">Girişe dön</a></p>
    }
  `
})
export class ForgotPage {
  private readonly session = inject(SessionService);
  email = '';
  readonly busy = signal(false);
  readonly sent = signal(false);
  submit(): void {
    this.busy.set(true);
    this.session.forgotPassword(this.email.trim()).subscribe({ next: () => this.sent.set(true), error: () => this.sent.set(true) });
  }
}
