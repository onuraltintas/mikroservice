import { Component, effect, inject, ChangeDetectionStrategy } from '@angular/core';
import { RouterLink } from '@angular/router';
import { LucideDynamicIcon } from '@lucide/angular';
import { ContentService } from '../../core/content.service';
import { homeJsonLd } from '../../core/public-seo';
import { SeoService } from '../../core/seo.service';
import { SessionService } from '../../core/session.service';

@Component({
  selector: 'app-landing',
  imports: [RouterLink, LucideDynamicIcon],
  styles: [`
    .hero-bg { background:
      radial-gradient(700px circle at 10% -10%, color-mix(in srgb, var(--c-brand-2) 28%, transparent), transparent 60%),
      radial-gradient(600px circle at 100% 10%, color-mix(in srgb, var(--c-accent) 22%, transparent), transparent 60%); }
    .float { animation: float 6s ease-in-out infinite; }
    .float-2 { animation: float 7s ease-in-out -2s infinite; }
    @keyframes float { 50% { transform: translateY(-8px); } }
    .feature { display:flex; flex-direction:column; gap:.75rem; }
  `],
  changeDetection: ChangeDetectionStrategy.Eager,
  template: `
    @let hero = c()['home.hero'];
    @let feat = c()['home.features'];
    @let cta = c()['home.cta'];
    <section class="hero-bg">
      <div class="max-w-6xl mx-auto px-4 pt-14 pb-20 grid gap-12 lg:grid-cols-[1.1fr_1fr] items-center">
        <div class="stack gap-6 page">
          @if (hero.badge) { <span class="chip chip-brand self-start"><svg lucideIcon="sparkles" class="size-3.5"></svg>{{ hero.badge }}</span> }
          <h1 class="!text-[clamp(2rem,1.4rem+2.6vw,3.4rem)] leading-[1.08]">{{ hero.titleStart }}<span style="color:var(--c-brand)">{{ hero.titleHighlight }}</span>{{ hero.titleEnd }}</h1>
          <p class="text-lg text-2 max-w-xl">{{ hero.text }}</p>
          <div class="row">
            <a [routerLink]="session.signedIn() ? '/panel' : '/kayit'" class="btn btn-primary !min-h-12 !px-6 text-base">{{ session.signedIn() ? 'Panele git' : hero.primaryCta }}<svg lucideIcon="arrow-right"></svg></a>
            <a routerLink="/iletisim" class="btn btn-secondary !min-h-12 !px-6 text-base"><svg lucideIcon="headset"></svg>{{ hero.secondaryCta }}</a>
          </div>
          <div class="row text-sm muted gap-5">@for (t of hero.trust; track $index) { <span class="row gap-1.5"><svg [lucideIcon]="content.icon(t.icon)" class="size-4" style="color:var(--c-brand)"></svg>{{ t.text }}</span> }</div>
        </div>

        <div class="relative h-[25rem] hidden sm:block" aria-hidden="true">
          <div class="card card-pad absolute left-0 right-10 top-2 float stack gap-3">
            <div class="row"><span class="icon-tile m-finance"><svg lucideIcon="wallet"></svg></span><div class="flex-1"><p class="text-sm muted">Kasım tahsilatı</p><p class="font-display num text-2xl font-extrabold">%87</p></div><span class="chip chip-success">+12%</span></div>
            <div class="h-2 rounded-full overflow-hidden" style="background:var(--c-surface-3)"><div class="h-full w-[87%]" style="background:linear-gradient(90deg,var(--c-brand-2),var(--c-brand))"></div></div>
            <div class="grid grid-cols-3 gap-2 text-center text-sm">
              <div class="p-2 rounded-[var(--r-sm)]" style="background:var(--c-surface-2)"><p class="muted text-xs">Kasa</p><p class="font-bold num">184.250 ₺</p></div>
              <div class="p-2 rounded-[var(--r-sm)]" style="background:var(--c-surface-2)"><p class="muted text-xs">Geciken</p><p class="font-bold num" style="color:var(--c-danger)">12.400 ₺</p></div>
              <div class="p-2 rounded-[var(--r-sm)]" style="background:var(--c-surface-2)"><p class="muted text-xs">Bildirim</p><p class="font-bold num">3</p></div>
            </div>
          </div>
          <div class="card p-4 absolute right-0 top-48 w-72 float-2 m-notice row">
            <span class="icon-tile"><svg lucideIcon="bell-ring"></svg></span><div class="flex-1"><p class="font-bold text-sm">Ödemeniz alındı</p><p class="text-xs muted">1.250,00 ₺ · Makbuz 2026-000214</p></div>
          </div>
          <div class="card p-4 absolute left-6 bottom-2 w-80 float m-payment row">
            <span class="icon-tile"><svg lucideIcon="file-spreadsheet"></svg></span><div class="flex-1"><p class="font-bold text-sm">Ekstre yüklendi</p><p class="text-xs muted">42 satır · 38'i kendiliğinden eşleşti</p></div><svg lucideIcon="circle-check" style="color:var(--c-success)"></svg>
          </div>
        </div>
      </div>
    </section>

    <section id="ozellikler" class="max-w-6xl mx-auto px-4 py-16 stack gap-10">
      <div class="text-center max-w-2xl mx-auto stack"><h2 class="!text-3xl font-extrabold">{{ feat.title }}</h2>
        <p class="muted">{{ feat.text }}</p></div>
      <div class="grid gap-4 sm:grid-cols-2 lg:grid-cols-4 stagger">
        @for (f of feat.items; track $index) {
          <div class="card card-pad feature card-hover" [class]="content.color(f.color)">
            <span class="icon-tile"><svg [lucideIcon]="content.icon(f.icon)"></svg></span><h3>{{ f.title }}</h3><p class="text-sm text-2">{{ f.text }}</p>
          </div>
        }
      </div>
    </section>

    <section style="background:var(--c-surface)" class="border-y" [style.border-color]="'var(--c-border)'">
      <div class="max-w-6xl mx-auto px-4 py-16 grid gap-10 lg:grid-cols-3">
        @for (r of c()['home.roles'].items; track $index) {
          <div class="stack" [class]="content.color(r.color)">
            <span class="icon-tile" style="width:3.25rem;height:3.25rem;border-radius:16px"><svg [lucideIcon]="content.icon(r.icon)"></svg></span>
            <h3 class="text-xl">{{ r.title }}</h3>
            <ul class="stack gap-2 text-sm text-2">@for (i of r.points; track $index) { <li class="row gap-2 items-start flex-nowrap"><svg lucideIcon="check" class="size-4 shrink-0 mt-0.5" style="color:var(--accent)"></svg>{{ i }}</li> }</ul>
          </div>
        }
      </div>
    </section>

    <section class="max-w-6xl mx-auto px-4 py-16">
      <div class="text-center stack max-w-xl mx-auto"><h2 class="!text-3xl font-extrabold">{{ c()['home.steps'].title }}</h2></div>
      <div class="grid gap-4 md:grid-cols-3 mt-8 stagger">
        @for (s of c()['home.steps'].items; track $index; let i = $index) {
          <div class="card card-pad stack"><span class="font-display text-4xl font-extrabold" style="color:var(--c-brand-2)">{{ i + 1 }}</span><h3>{{ s.title }}</h3><p class="text-sm text-2">{{ s.text }}</p></div>
        }
      </div>
    </section>

    <section class="max-w-6xl mx-auto px-4 pb-4">
      <div class="card card-pad text-center stack items-center py-12" style="background:linear-gradient(135deg,var(--c-brand),var(--c-brand-strong));border:0;color:#fff">
        <h2 class="!text-white !text-3xl font-extrabold">{{ cta.title }}</h2>
        <p class="opacity-90 max-w-lg">{{ cta.text }}</p>
        <div class="row justify-center"><a routerLink="/kayit" class="btn !min-h-12 !px-6" style="background:#fff;color:var(--c-brand-strong)">{{ cta.primary }}</a>
          <a routerLink="/fiyatlar" class="btn !min-h-12 !px-6" style="background:rgb(255 255 255 / .15);color:#fff">{{ cta.secondary }}</a></div>
      </div>
    </section>
  `
})
export class LandingPage {
  readonly session = inject(SessionService);
  readonly content = inject(ContentService);
  readonly c = this.content.content;
  private readonly seo = inject(SeoService);

  constructor() {
    this.content.load();
    effect(() => {
      const c = this.c();
      this.seo.set({ title: c.seo.home.title, description: c.seo.home.description, path: '/', index: true, jsonLd: homeJsonLd(c) });
    });
  }
}
