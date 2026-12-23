import { Component, effect, inject, ChangeDetectionStrategy } from '@angular/core';
import { RouterLink } from '@angular/router';
import { LucideDynamicIcon } from '@lucide/angular';
import { ContentService } from '../../core/content.service';
import { pricingJsonLd } from '../../core/public-seo';
import { SeoService } from '../../core/seo.service';

@Component({
  selector: 'app-pricing',
  imports: [RouterLink, LucideDynamicIcon],
  changeDetection: ChangeDetectionStrategy.Eager,
  template: `
    @let p = c().pricing;
    <section class="max-w-6xl mx-auto px-4 py-14 stack gap-10 page">
      <div class="text-center max-w-2xl mx-auto stack">
        <h1 class="!text-4xl">{{ p.title }}</h1>
        <p class="muted text-lg">{{ p.text }}</p>
      </div>
      <div class="grid gap-4 md:grid-cols-2 lg:grid-cols-4 stagger">
        @for (t of p.tiers; track $index) {
          <div class="card card-pad stack" [class.card-accent]="t.popular" [class]="content.color(t.color)" [style.border-color]="t.popular ? 'var(--c-brand)' : null">
            @if (t.popular) { <span class="chip chip-brand self-start">En çok tercih edilen</span> }
            <span class="icon-tile"><svg [lucideIcon]="content.icon(t.icon)"></svg></span>
            <h2>{{ t.name }}</h2>
            <p class="font-display text-3xl font-extrabold">{{ t.units }}</p>
            <p class="text-sm muted">{{ t.text }}</p>
            <a routerLink="/iletisim" [queryParams]="{ konu: t.name }" class="btn" [class.btn-primary]="t.popular" [class.btn-secondary]="!t.popular">Teklif alın</a>
          </div>
        }
      </div>
      <div class="card card-pad grid gap-6 md:grid-cols-2">
        <div class="stack"><h3>{{ p.includedTitle }}</h3>
          <ul class="grid sm:grid-cols-2 gap-2 text-sm">@for (f of p.included; track $index) { <li class="row gap-2 flex-nowrap items-start"><svg lucideIcon="check" class="size-4 shrink-0 mt-0.5" style="color:var(--c-brand)"></svg>{{ f }}</li> }</ul></div>
        <div class="stack"><h3>{{ p.faqTitle }}</h3>
          @for (q of p.faq; track $index) { <details class="p-3 rounded-[var(--r-md)]" style="background:var(--c-surface-2)"><summary class="font-semibold cursor-pointer">{{ q.q }}</summary><p class="text-sm text-2 mt-2">{{ q.a }}</p></details> }</div>
      </div>
    </section>
  `
})
export class PricingPage {
  readonly content = inject(ContentService);
  readonly c = this.content.content;
  private readonly seo = inject(SeoService);

  constructor() {
    this.content.load();
    effect(() => {
      const c = this.c();
      this.seo.set({ title: c.seo.pricing.title, description: c.seo.pricing.description, path: '/fiyatlar', index: true, jsonLd: pricingJsonLd(c) });
    });
  }
}
