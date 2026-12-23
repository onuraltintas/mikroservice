import { Location } from '@angular/common';
import { Component, inject, input, ChangeDetectionStrategy } from '@angular/core';
import { Router, RouterLink } from '@angular/router';
import { ThemeService } from '../theme';

/**
 * 11.12.2026 design: sign-in and sign-up frame like maxkampüs and maxkoç (ds-auth). On the left what maxöğren gives
 * (lavender, the "i" mark, a sample week), on the right the form. On a phone only the form shows.
 */
@Component({
  selector: 'mo-auth-layout', standalone: true, imports: [RouterLink],
  changeDetection: ChangeDetectionStrategy.Eager,
  template: `<div class="ds-auth ds-auth--lively mo-auth">
    <aside class="ds-auth__visual mo-auth__visual" aria-label="maxöğren">
      <span class="mo-auth__glow mo-auth__glow--a" aria-hidden="true"></span>
      <span class="mo-auth__glow mo-auth__glow--b" aria-hidden="true"></span>
      <svg class="ds-auth-mark mo-auth__mark" aria-hidden="true" viewBox="0 0 520 700">
        <rect class="ds-auth-mark__stem" x="210" y="290" width="130" height="390" rx="65"></rect>
        <path class="ds-auth-mark__arc" d="M150 200c40-80 120-120 190-108" pathLength="1" fill="none" stroke-width="22" stroke-linecap="round"></path>
        <circle class="ds-auth-mark__dot" cx="370" cy="110" r="78"></circle>
      </svg>
      <span class="ds-auth__place ds-rise" style="--i:0">maxogren.eduivme.com</span>
      <p class="ds-auth__headline ds-rise" style="--i:1">{{ headline() }}</p>
      <p class="ds-auth__sub ds-rise" style="--i:2">{{ sub() }}</p>
      <div class="ds-auth__sample mo-auth__sample ds-rise" style="--i:3" aria-hidden="true">
        <div class="mo-auth__sample-top"><strong>Bu hafta</strong><span>3 konu</span></div>
        @for (row of sample; track row.name) {
          <div class="mo-auth__row"><span class="mo-auth__tag" [attr.data-tone]="row.tone">{{ row.name }}</span>
            <span class="mo-auth__track"><span class="mo-auth__fill" [class.mo-auth__fill--low]="row.value < 30" [style.width.%]="row.value"></span></span>
            <span class="mo-auth__value">%{{ row.value }}</span></div>
        }
      </div>
    </aside>
    <main class="ds-auth__main">
      <div class="ds-auth__theme"><button type="button" class="ds-btn ds-btn--secondary mo-auth__theme" (click)="theme.toggle()">{{ theme.dark() ? 'Açık tema' : 'Koyu tema' }}</button></div>
      <div class="ds-auth__panel">
        <button type="button" class="ds-link ds-back-link mo-auth__back" (click)="back()">← Geri</button>
        <a routerLink="/" class="ds-auth__brand" aria-label="maxöğren ana sayfa">
          <svg width="40" height="40" viewBox="0 0 64 64" aria-hidden="true" class="mo-auth__logo"><rect width="64" height="64" rx="16" class="mo-auth__logo-bg"></rect>
            <rect x="27" y="26" width="10" height="24" rx="5" class="mo-auth__logo-stem"></rect><circle cx="32" cy="15" r="6" class="mo-auth__logo-dot"></circle>
            <rect x="18" y="53" width="28" height="3" rx="1.5" class="mo-auth__logo-dot"></rect></svg>
          <span><span class="ds-auth__brand-name">maxöğren</span><span class="ds-auth__brand-note">bir eduivme markası</span></span>
        </a>
        <ng-content />
      </div>
    </main>
  </div>`
})
export class AuthLayoutComponent {
  readonly headline = input('Kaldığın yerden devam et.');
  readonly sub = input('Ödevlerin, yarım kalan konuların ve eksik kazanımların seni bekliyor.');
  readonly theme = inject(ThemeService);
  private readonly location = inject(Location);
  private readonly router = inject(Router);
  readonly sample = [
    { name: 'Matematik', tone: 'math', value: 80 },
    { name: 'Fen', tone: 'science', value: 45 },
    { name: 'Türkçe', tone: 'turkish', value: 20 }
  ];

  /** The page the student came from inside maxöğren; else the sign-in page. Angular numbers in-app navigations. */
  back(): void {
    const navigationId = (globalThis.history?.state as { navigationId?: number } | null)?.navigationId ?? 1;
    if (navigationId > 1) this.location.back();
    else void this.router.navigateByUrl('/giris');
  }
}
