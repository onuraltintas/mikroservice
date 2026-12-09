import { Component, inject } from '@angular/core';
import { Router, RouterLink, RouterLinkActive, RouterOutlet } from '@angular/router';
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
        </nav>
      }
      <span class="spacer"></span>
      <button type="button" class="ghost" (click)="theme.toggle()" [attr.aria-pressed]="theme.dark()">{{ theme.dark() ? 'Açık tema' : 'Koyu tema' }}</button>
      @if (session.signedIn()) {
        <span class="who">{{ session.name() }}</span>
        <button type="button" class="ghost" (click)="logout()">Çıkış</button>
      }
    </header>
    <main id="main" tabindex="-1"><router-outlet /></main>
    <footer><span>maxöğren · bir eduivme markası</span></footer>`
})
export class AppComponent {
  readonly session = inject(LearningSession);
  readonly theme = inject(ThemeService);
  private readonly router = inject(Router);

  async logout(): Promise<void> {
    await this.session.logout();
    await this.router.navigateByUrl('/giris');
  }
}
