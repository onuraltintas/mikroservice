import { Component, DestroyRef, effect, inject } from '@angular/core';
import { Router, RouterLink, RouterLinkActive, RouterOutlet } from '@angular/router';
import { AccountApi } from './account-api';
import { TutorApi } from './tutor-api';
import { LearningSession } from './session';
import { ThemeService } from './theme';

/** ADR-004 L1.8: maxöğren's shell: the brand, the student's four places and the theme switch. */
@Component({
  selector: 'mo-root', standalone: true, imports: [RouterOutlet, RouterLink, RouterLinkActive],
  template: `<a class="skip" href="#main">İçeriğe geç</a>
    <header class="bar">
      <a class="brand" routerLink="/" aria-label="maxöğren ana sayfa"><img src="brand/maxogren.svg" alt="" width="32" height="32"><strong>maxöğren</strong></a>
      @if (session.signedIn()) {
        <nav aria-label="Ana menü">
          <a routerLink="/" routerLinkActive="active" ariaCurrentWhenActive="page" [routerLinkActiveOptions]="{ exact: true }">Derslerim</a>
          <a routerLink="/odevlerim" routerLinkActive="active" ariaCurrentWhenActive="page">Ödevlerim</a>
          <a routerLink="/raporlarim" routerLinkActive="active" ariaCurrentWhenActive="page">Raporlarım</a>
          <a routerLink="/takibimdekiler" routerLinkActive="active" ariaCurrentWhenActive="page">Takibimdekiler</a>
          @if (tutor.enabled()) { <a routerLink="/yardimci" routerLinkActive="active" ariaCurrentWhenActive="page">Çalışma yardımcısı</a> }
          <a routerLink="/velim" routerLinkActive="active" ariaCurrentWhenActive="page">Velim</a>
          <a routerLink="/paketlerim" routerLinkActive="active" ariaCurrentWhenActive="page">Paketlerim</a>
        </nav>
      }
      <span class="spacer"></span>
      @if (session.signedIn()) {
        <a class="bell" routerLink="/bildirimler" routerLinkActive="active" ariaCurrentWhenActive="page"
          [attr.aria-label]="account.unread() ? 'Bildirimler, ' + account.unread() + ' okunmamış' : 'Bildirimler'">
          <svg aria-hidden="true" viewBox="0 0 24 24" width="22" height="22"><path fill="currentColor" d="M12 22a2.5 2.5 0 0 0 2.45-2h-4.9A2.5 2.5 0 0 0 12 22Zm7-6V11a7 7 0 0 0-5.5-6.84V3.5a1.5 1.5 0 0 0-3 0v.66A7 7 0 0 0 5 11v5l-2 2v1h18v-1l-2-2Z"/></svg>
          @if (account.unread()) { <span class="count" aria-hidden="true">{{ account.unread() > 9 ? '9+' : account.unread() }}</span> }
        </a>
      }
      <button type="button" class="ghost" (click)="theme.toggle()" [attr.aria-pressed]="theme.dark()">{{ theme.dark() ? 'Açık tema' : 'Koyu tema' }}</button>
      @if (session.signedIn()) {
        <a class="who" routerLink="/profilim" routerLinkActive="active" ariaCurrentWhenActive="page">{{ session.name() || 'Profilim' }}</a>
        <button type="button" class="ghost" (click)="logout()">Çıkış</button>
      }
    </header>
    <main id="main" tabindex="-1"><router-outlet /></main>
    <footer><span>maxöğren · bir eduivme markası</span></footer>`
})
export class AppComponent {
  readonly session = inject(LearningSession);
  readonly theme = inject(ThemeService);
  readonly account = inject(AccountApi);
  /** ADR-005 A4: the helper's menu item shows only where ai-service is configured. */
  readonly tutor = inject(TutorApi);
  private readonly router = inject(Router);

  constructor() {
    // ADR-004 L2.4: the badge is asked when the student signs in and every two minutes after; a failure waits for the next turn.
    const ask = () => { if (this.session.signedIn() && globalThis.document?.visibilityState !== 'hidden') this.account.inbox().subscribe({ error: () => undefined }); };
    effect(() => { if (this.session.signedIn()) { ask(); this.tutor.load().subscribe({ error: () => undefined }); } });
    const timer = setInterval(ask, 120_000);
    inject(DestroyRef).onDestroy(() => clearInterval(timer));
  }

  async logout(): Promise<void> {
    await this.session.logout();
    await this.router.navigateByUrl('/giris');
  }
}
