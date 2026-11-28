import { Component, inject, signal } from '@angular/core';
import { RouterLink, RouterLinkActive, RouterOutlet } from '@angular/router';
import { LucideDynamicIcon } from '@lucide/angular';
import { CompanyService } from '../core/company.service';
import { SessionService } from '../core/session.service';
import { ThemeService } from '../core/theme.service';
import { BrandComponent } from './brand.component';

@Component({
  selector: 'app-public-layout',
  imports: [RouterOutlet, RouterLink, RouterLinkActive, LucideDynamicIcon, BrandComponent],
  styles: [`
    .top-link { padding:.5rem .8rem; border-radius:var(--r-sm); font-weight:600; color:var(--c-text-2); text-decoration:none; }
    .top-link:hover, .top-link.active { color:var(--c-brand); background:var(--c-brand-tint); text-decoration:none; }
    footer a { color: var(--c-text-2); }
  `],
  template: `
    <header class="sticky top-0 z-40 backdrop-blur-md border-b" style="background:color-mix(in srgb, var(--c-page) 85%, transparent);border-color:var(--c-border)">
      <div class="max-w-6xl mx-auto h-16 px-4 flex items-center gap-3">
        <app-brand />
        <nav class="hidden md:flex items-center gap-1 ml-6" aria-label="Site menüsü">
          <a class="top-link" routerLink="/" fragment="ozellikler">Özellikler</a>
          <a class="top-link" routerLink="/fiyatlar" routerLinkActive="active">Fiyatlar</a>
          <a class="top-link" routerLink="/iletisim" routerLinkActive="active">İletişim</a>
        </nav>
        <span class="spacer"></span>
        <button class="btn btn-ghost btn-icon" (click)="theme.toggle()" aria-label="Temayı değiştir"><svg [lucideIcon]="theme.mode() === 'dark' ? 'sun' : 'moon'"></svg></button>
        @if (session.signedIn()) {
          <a class="btn btn-primary" routerLink="/panel"><svg lucideIcon="layout-dashboard"></svg>Panele git</a>
        } @else {
          <a class="btn btn-ghost hidden sm:inline-flex" routerLink="/giris">Giriş</a>
          <a class="btn btn-primary" routerLink="/kayit">Ücretsiz dene</a>
        }
        <button class="btn btn-ghost btn-icon md:hidden" (click)="menu.set(!menu())" aria-label="Menü"><svg [lucideIcon]="menu() ? 'x' : 'menu'"></svg></button>
      </div>
      @if (menu()) {
        <nav class="md:hidden px-4 pb-3 flex flex-col gap-1" (click)="menu.set(false)">
          <a class="top-link" routerLink="/" fragment="ozellikler">Özellikler</a>
          <a class="top-link" routerLink="/fiyatlar">Fiyatlar</a>
          <a class="top-link" routerLink="/iletisim">İletişim</a>
          @if (!session.signedIn()) { <a class="top-link" routerLink="/giris">Giriş yap</a> }
        </nav>
      }
    </header>

    <main><router-outlet /></main>

    <footer class="border-t mt-16" style="border-color:var(--c-border);background:var(--c-surface)">
      <div class="max-w-6xl mx-auto px-4 py-10 grid gap-8 md:grid-cols-4 text-sm">
        <div class="md:col-span-2 flex flex-col gap-3">
          <app-brand tagline="Apartman ve site yönetimi" />
          <p class="muted max-w-sm">Aidat, tahsilat, banka ekstresi, bildirimler ve şeffaf raporlar tek yerde. Yöneticiler, kat malikleri ve kiracılar için.</p>
          @if (company.info(); as c) { <p class="muted text-xs">{{ c.legalName }}</p> }
        </div>
        <div class="flex flex-col gap-2">
          <p class="font-bold">Ürün</p>
          <a routerLink="/" fragment="ozellikler">Özellikler</a>
          <a routerLink="/fiyatlar">Fiyatlar</a>
          <a routerLink="/giris">Giriş yap</a>
          <a routerLink="/yasal/kvkk">KVKK aydınlatma metni</a>
          <a routerLink="/yasal/gizlilik">Gizlilik politikası</a>
          <a routerLink="/yasal/kullanim">Kullanım koşulları</a>
          <a routerLink="/yasal/cerez">Çerez politikası</a>
        </div>
        <div class="flex flex-col gap-2">
          <p class="font-bold">İletişim</p>
          @if (company.info(); as c) {
            @if (c.phone) { <a class="row gap-2" [href]="company.tel(c.phone)"><svg lucideIcon="phone" class="size-4"></svg>{{ c.phone }}</a> }
            @if (c.secondaryPhone) { <a class="row gap-2" [href]="company.tel(c.secondaryPhone)"><svg lucideIcon="phone" class="size-4"></svg>{{ c.secondaryPhone }}</a> }
            @if (c.whatsApp) { <a class="row gap-2" [href]="'https://wa.me/' + c.whatsApp" target="_blank" rel="noopener"><svg lucideIcon="message-circle" class="size-4"></svg>WhatsApp</a> }
            @if (c.email) { <a class="row gap-2" [href]="'mailto:' + c.email"><svg lucideIcon="mail" class="size-4"></svg>{{ c.email }}</a> }
            @if (c.address) { <span class="row gap-2 muted"><svg lucideIcon="map-pin" class="size-4"></svg>{{ c.address }}{{ c.city ? ', ' + c.city : '' }}</span> }
            @if (c.companyWebsite) { <a class="row gap-2" [href]="c.companyWebsite" target="_blank" rel="noopener"><svg lucideIcon="globe" class="size-4"></svg>{{ c.companyWebsite.replace('https://', '') }}</a> }
          }
        </div>
      </div>
      <div class="border-t py-4 text-center text-xs muted" style="border-color:var(--c-border)">© {{ year }} {{ company.info()?.legalName ?? 'OnAl Yazılım' }}. Tüm hakları saklıdır.</div>
    </footer>
  `
})
export class PublicLayoutComponent {
  readonly session = inject(SessionService);
  readonly theme = inject(ThemeService);
  readonly company = inject(CompanyService);
  readonly menu = signal(false);
  readonly year = new Date().getFullYear();
  constructor() { this.company.load(); }
}
