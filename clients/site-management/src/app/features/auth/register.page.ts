import { Component, OnInit, computed, inject, input, signal, ChangeDetectionStrategy } from '@angular/core';
import { HttpClient } from '@angular/common/http';
import { FormsModule } from '@angular/forms';
import { Router, RouterLink } from '@angular/router';
import { LucideDynamicIcon } from '@lucide/angular';
import { ROLE_LABEL } from '../../core/models';
import { SessionService, errorText } from '../../core/session.service';
import { ToastService } from '../../core/toast.service';

@Component({
  selector: 'app-register',
  imports: [FormsModule, RouterLink, LucideDynamicIcon],
  changeDetection: ChangeDetectionStrategy.Eager,
  template: `
    @if (sent()) {
      <div class="text-center stack items-center">
        <span class="icon-tile m-payment" style="width:4rem;height:4rem;border-radius:20px;animation:pop var(--d-slow) var(--ease)"><svg lucideIcon="mail"></svg></span>
        <h1>E-postanızı kontrol edin</h1>
        <p class="muted"><strong>{{ email }}</strong> adresine bir doğrulama bağlantısı gönderdik. Bağlantıya tıkladıktan sonra giriş yapabilirsiniz.</p>
        <button class="btn btn-secondary" (click)="resend()" [disabled]="busy()"><svg lucideIcon="send"></svg>Bağlantıyı yeniden gönder</button>
        <a routerLink="/giris" class="font-semibold text-sm">Giriş sayfasına dön</a>
      </div>
    } @else {
      <h1>Hesap oluşturun</h1>
      <p class="muted mt-2">{{ inviteText() ?? '30 gün ücretsiz deneyin; kart bilgisi istemiyoruz.' }}</p>
      <form class="stack mt-7" (ngSubmit)="submit()" #f="ngForm">
        <div class="grid grid-cols-2 gap-3">
          <div class="field"><label for="fn">Ad</label><input id="fn" name="fn" class="input" required autocomplete="given-name" [(ngModel)]="firstName" /></div>
          <div class="field"><label for="ln">Soyad</label><input id="ln" name="ln" class="input" required autocomplete="family-name" [(ngModel)]="lastName" /></div>
        </div>
        <div class="field"><label for="em">E-posta</label><input id="em" name="em" type="email" class="input" required autocomplete="email" [(ngModel)]="email" /></div>
        <div class="field"><label for="ph">Cep telefonu <span class="muted font-normal">(isteğe bağlı)</span></label><input id="ph" name="ph" type="tel" class="input" autocomplete="tel" placeholder="05xx xxx xx xx" [(ngModel)]="phone" /></div>
        <div class="field">
          <label for="pw">Şifre</label>
          <div class="relative">
            <input id="pw" name="pw" [type]="show() ? 'text' : 'password'" class="input pr-12" required minlength="8" autocomplete="new-password" [(ngModel)]="password" aria-describedby="pw-hint" />
            <button type="button" class="btn btn-ghost btn-icon btn-sm absolute right-1 top-1/2 -translate-y-1/2" (click)="show.set(!show())" [attr.aria-label]="show() ? 'Şifreyi gizle' : 'Şifreyi göster'" [attr.aria-pressed]="show()">
            <svg [lucideIcon]="show() ? 'eye-off' : 'eye'"></svg>
          </button>
          </div>
          <span class="hint" id="pw-hint">En az 8 karakter; büyük harf, küçük harf ve rakam içersin.</span>
        </div>
        <div class="field">
          <label for="pw2">Şifre (tekrar)</label>
          <input id="pw2" name="pw2" [type]="show() ? 'text' : 'password'" class="input" required autocomplete="new-password" [(ngModel)]="password2"
            [attr.aria-invalid]="mismatch() ? 'true' : null" aria-describedby="pw2-hint" />
          @if (mismatch()) { <span class="hint" id="pw2-hint" style="color:var(--c-danger)">Şifreler aynı değil.</span> }
        </div>
        <label class="check"><input type="checkbox" name="kvkk" [(ngModel)]="kvkk" required />
          <span><a routerLink="/yasal/kvkk" target="_blank">KVKK aydınlatma metnini</a> okudum, <a routerLink="/yasal/kullanim" target="_blank">kullanım koşullarını</a> kabul ediyorum.</span></label>
        @if (error()) { <div class="alert alert-danger" role="alert"><svg lucideIcon="circle-x"></svg><span>{{ error() }}</span></div> }
        <button class="btn btn-primary btn-block" type="submit" [disabled]="busy() || !f.valid || !kvkk || mismatch()">
          @if (busy()) { <svg lucideIcon="refresh-cw" class="animate-spin"></svg> } Hesabımı oluştur
        </button>
      </form>
      <p class="text-center muted text-sm mt-6">Zaten hesabınız var mı? <a [routerLink]="'/giris'" [queryParams]="invite() ? { invite: invite() } : {}" class="font-bold">Giriş yapın</a></p>
    }
  `
})
export class RegisterPage implements OnInit {
  private readonly session = inject(SessionService);
  private readonly http = inject(HttpClient);
  private readonly toast = inject(ToastService);
  private readonly router = inject(Router);
  readonly invite = input<string>();
  firstName = ''; lastName = ''; email = ''; phone = ''; password = ''; password2 = ''; kvkk = false;
  readonly show = signal(false);
  /** True once the second box has text that differs from the first. */
  mismatch(): boolean { return this.password2.length > 0 && this.password !== this.password2; }
  readonly busy = signal(false);
  readonly sent = signal(false);
  readonly error = signal<string | null>(null);
  readonly preview = signal<{ isValid: boolean; propertyName?: string; role?: number } | null>(null);
  readonly inviteText = computed(() => {
    const p = this.preview();
    return p?.isValid ? `${p.propertyName} sitesine ${ROLE_LABEL[p.role ?? 0]?.toLocaleLowerCase('tr')} olarak davet edildiniz.` : null;
  });

  ngOnInit(): void {
    const t = this.invite();
    if (t) this.http.get<{ isValid: boolean; propertyName?: string; role?: number }>(`/api/site-management/v1/public/invitations/${encodeURIComponent(t)}/preview`)
      .subscribe({ next: p => this.preview.set(p), error: () => {} });
  }

  submit(): void {
    if (!/[a-zçğıöşü]/.test(this.password) || !/[A-ZÇĞİÖŞÜ]/.test(this.password) || !/\d/.test(this.password) || this.password.length < 8) {
      this.error.set('Şifre en az 8 karakter olmalı; büyük harf, küçük harf ve rakam içermelidir.'); return;
    }
    if (this.password !== this.password2) { this.error.set('Şifreler aynı değil.'); return; }
    this.busy.set(true); this.error.set(null);
    this.session.register({ email: this.email.trim(), password: this.password, firstName: this.firstName.trim(), lastName: this.lastName.trim(),
      phone: this.phone.trim() || undefined, inviteToken: this.invite() ?? null, acceptKvkk: this.kvkk }).subscribe({
      next: r => {
        this.busy.set(false);
        if (r.verificationEmail === 'notRequired') { this.toast.success('Hesabınız hazır. Giriş yapabilirsiniz.'); this.router.navigate(['/giris'], { queryParams: this.invite() ? { invite: this.invite() } : {} }); }
        else this.sent.set(true);
      },
      error: e => { this.busy.set(false); this.error.set(errorText(e, 'Kayıt tamamlanamadı.')); }
    });
  }

  resend(): void {
    this.busy.set(true);
    this.session.resendVerification(this.email.trim()).subscribe({
      next: () => { this.busy.set(false); this.toast.success('Doğrulama bağlantısı yeniden gönderildi.'); },
      error: () => { this.busy.set(false); this.toast.info('Birkaç dakika sonra tekrar deneyin.'); }
    });
  }
}
