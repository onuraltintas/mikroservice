import { Component, inject, input, signal, ChangeDetectionStrategy } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { LucideDynamicIcon } from '@lucide/angular';
import { SessionService, errorText } from '../../core/session.service';

@Component({
  selector: 'app-reset',
  imports: [FormsModule, RouterLink, LucideDynamicIcon],
  changeDetection: ChangeDetectionStrategy.Eager,
  template: `
    @if (done()) {
      <div class="text-center stack items-center">
        <span class="icon-tile" style="width:4rem;height:4rem;border-radius:20px;animation:pop var(--d-slow) var(--ease)"><svg lucideIcon="circle-check"></svg></span>
        <h1>Şifreniz yenilendi</h1>
        <a routerLink="/giris" class="btn btn-primary">Giriş yap</a>
      </div>
    } @else {
      <h1>Yeni şifre belirleyin</h1>
      <p class="muted mt-2">{{ email() }}</p>
      <form class="stack mt-7" (ngSubmit)="submit()" #f="ngForm">
        <div class="field"><label for="pw">Yeni şifre</label><div class="relative"><input id="pw" name="pw" [type]="show() ? 'text' : 'password'" class="input pr-12" required minlength="8" autocomplete="new-password" [(ngModel)]="password" /><button type="button" class="btn btn-ghost btn-icon btn-sm absolute right-1 top-1/2 -translate-y-1/2" (click)="show.set(!show())" [attr.aria-label]="show() ? 'Şifreyi gizle' : 'Şifreyi göster'" [attr.aria-pressed]="show()"><svg [lucideIcon]="show() ? 'eye-off' : 'eye'"></svg></button></div>
          <span class="hint">En az 8 karakter; büyük harf, küçük harf ve rakam.</span></div>
        <div class="field"><label for="pw2">Yeni şifre (tekrar)</label><input id="pw2" name="pw2" [type]="show() ? 'text' : 'password'" class="input" required autocomplete="new-password" [(ngModel)]="password2" /></div>
        @if (error()) { <div class="alert alert-danger"><svg lucideIcon="circle-x"></svg><span>{{ error() }}</span></div> }
        <button class="btn btn-primary btn-block" [disabled]="busy() || !f.valid">Şifremi yenile</button>
      </form>
    }
  `
})
export class ResetPage {
  private readonly session = inject(SessionService);
  readonly token = input<string>('');
  readonly email = input<string>('');
  password = ''; password2 = '';
  readonly show = signal(false);
  readonly busy = signal(false);
  readonly done = signal(false);
  readonly error = signal<string | null>(null);
  submit(): void {
    if (this.password !== this.password2) { this.error.set('Şifreler aynı değil.'); return; }
    this.busy.set(true); this.error.set(null);
    this.session.resetPassword(this.email(), this.token(), this.password).subscribe({
      next: () => this.done.set(true),
      error: e => { this.busy.set(false); this.error.set(errorText(e, 'Bağlantının süresi dolmuş olabilir. Yeni bağlantı isteyin.')); }
    });
  }
}
