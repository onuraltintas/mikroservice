import { Component, OnInit, inject, input, signal, ChangeDetectionStrategy } from '@angular/core';
import { Router, RouterLink } from '@angular/router';
import { GuardianInvitationInfo, MaxkampusApi } from '../core/api';
import { problemCode, problemText } from '../core/problem';
import { Seo } from '../core/seo';
import { MaxkampusSession } from '../core/session.service';
import { trDate } from '../core/text';
import { AuthLayoutComponent } from './auth-layout.component';
import { GoogleSignup } from './google-signup';

/** Turkish text for the problems accepting a guardian invitation can meet. */
export function guardianAcceptProblem(error: unknown): string {
  switch (problemCode(error)) {
    case 'Invitation.OtherEmail': return 'Davet başka bir e-posta adresine gönderildi. O adresle giriş yapın.';
    case 'Invitation.NotAvailable': return 'Bu davet artık geçerli değil. Kurumdan daveti yeniden göndermesini isteyin.';
    case 'Guardian.AlreadyLinked': return 'Bu veli kaydına başka bir hesap bağlı. Kurumla iletişime geçin.';
    default: return problemText(error, 'Davet kabul edilemedi. Sayfayı yenileyip yeniden deneyin.');
  }
}

/**
 * /veli-davet/:kod (veli planı Aşama 3, 18.12.2026): an institution invites a guardian it recorded to open an account.
 * Accepting links the account to that guardian record; the guardian then sees the children linked to it.
 */
@Component({
  selector: 'mk-guardian-invite',
  standalone: true,
  imports: [RouterLink, AuthLayoutComponent],
  changeDetection: ChangeDetectionStrategy.Eager,
  template: `
    <mk-auth-layout [headline]="info() ? info()!.workspaceName + ' sizi davet etti' : 'Veli daveti'">
      @if (loading()) { <p role="status"><span class="ds-spinner" aria-hidden="true"></span> Davet açılıyor</p> }
      @else if (!info()) {
        <div class="ds-auth__heading"><h1 class="ds-auth__title">Davet bulunamadı</h1></div>
        <p class="ds-alert" role="alert">Bu davet bağlantısı geçersiz. Kurumdan daveti yeniden göndermesini isteyin.</p>
      } @else if (info()!.status !== 'Pending') {
        <div class="ds-auth__heading"><h1 class="ds-auth__title">{{ info()!.status === 'Accepted' ? 'Davet kabul edildi' : 'Davet geçerli değil' }}</h1></div>
        @if (info()!.status === 'Accepted') { <p>Bu davet kabul edildi. <a routerLink="/giris">Giriş yapıp</a> çocuklarınızın sayfasına geçin.</p> }
        @else { <p class="ds-alert" role="alert">{{ info()!.status === 'Expired' ? 'Davetin süresi doldu.' : 'Davet geri alındı.' }} Kurumdan daveti yeniden göndermesini isteyin.</p> }
      } @else {
        <div class="ds-auth__heading"><h1 class="ds-auth__title">{{ info()!.workspaceName }} sizi veli olarak davet etti</h1>
          <p class="ds-auth__lead">Hesabınızı bağladığınızda kurumun size bağladığı çocuklarınızı görürsünüz. Davet {{ info()!.email }} adresine gönderildi;
            {{ date(info()!.expiresAt) }} tarihine kadar geçerli.</p></div>
        @if (session.signedIn()) {
          @if (sameEmail()) {
            @if (error()) { <p class="ds-alert" role="alert">{{ error() }}</p> }
            <button type="button" class="ds-btn ds-btn--primary ds-btn--large ds-btn--block" (click)="accept()" [disabled]="busy()">
              {{ busy() ? 'Bağlanıyor' : 'Daveti kabul et' }}</button>
          } @else {
            <p class="ds-alert ds-alert--warning" role="alert">Şu an {{ session.email() }} ile girdiniz. Davet {{ info()!.email }} adresine gönderildi; çıkış yapıp o adresle girin.</p>
            <button type="button" class="ds-btn ds-btn--secondary ds-btn--block" (click)="signOut()">Çıkış yap</button>
          }
        } @else {
          <a class="ds-btn ds-btn--primary ds-btn--large ds-btn--block" routerLink="/kayit" [queryParams]="{ veli: kod() }">Hesap açıp bağlan</a>
          <a class="ds-btn ds-btn--secondary ds-btn--block" routerLink="/giris" [queryParams]="{ donus: '/veli-davet/' + kod() }">maxkampüs hesabımla giriş yap</a>
          <p class="ds-field__hint">maxkoç ya da Master Hızlı Okuma hesabınız varsa "Hesap açıp bağlan" deyip o hesabın e-posta ve şifresini yazın.</p>
        }
      }
    </mk-auth-layout>
  `
})
export class GuardianInviteComponent implements OnInit {
  private readonly api = inject(MaxkampusApi);
  private readonly router = inject(Router);
  private readonly seo = inject(Seo);
  private readonly signup = inject(GoogleSignup);
  readonly session = inject(MaxkampusSession);
  readonly kod = input.required<string>();
  readonly info = signal<GuardianInvitationInfo | null>(null);
  readonly loading = signal(true);
  readonly busy = signal(false);
  readonly error = signal('');
  readonly date = trDate;

  sameEmail(): boolean { return (this.session.email() ?? '').toLowerCase() === this.info()?.email.toLowerCase(); }

  async ngOnInit(): Promise<void> {
    this.seo.set({ title: 'Veli daveti', path: '/veli-davet', noindex: true });
    this.signup.rememberGuardianInvite(this.kod());
    await this.session.ensure().catch(() => false);
    this.info.set(await this.api.guardianInvitation(this.kod()).catch(() => null));
    // A closed invitation stays closed: do not send every later sign-in back here.
    if (this.info()?.status !== 'Pending') this.signup.rememberGuardianInvite(null);
    this.loading.set(false);
  }

  async accept(): Promise<void> {
    this.busy.set(true); this.error.set('');
    try {
      await this.api.acceptGuardianInvitation(this.kod());
      this.signup.rememberGuardianInvite(null);
      // The role only chooses the page the next session opens; the link itself is already made.
      await this.api.joinAsGuardian().catch(() => undefined);
      await this.session.refresh().catch(() => false);
      await this.router.navigateByUrl('/veli');
    } catch (error) {
      this.error.set(guardianAcceptProblem(error));
    } finally { this.busy.set(false); }
  }

  async signOut(): Promise<void> { await this.session.signOut(); }
}
