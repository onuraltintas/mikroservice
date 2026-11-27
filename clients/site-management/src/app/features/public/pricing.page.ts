import { Component } from '@angular/core';
import { RouterLink } from '@angular/router';
import { LucideDynamicIcon } from '@lucide/angular';

@Component({
  selector: 'app-pricing',
  imports: [RouterLink, LucideDynamicIcon],
  template: `
    <section class="max-w-6xl mx-auto px-4 py-14 stack gap-10 page">
      <div class="text-center max-w-2xl mx-auto stack">
        <h1 class="!text-4xl">Daire sayısına göre, sade fiyat</h1>
        <p class="muted text-lg">Her planda tüm özellikler var. 30 gün ücretsiz deneyin; beğenirseniz havale/EFT ile yıllık ya da aylık ödeyin.</p>
      </div>
      <div class="grid gap-4 md:grid-cols-2 lg:grid-cols-4 stagger">
        @for (t of tiers; track t.name) {
          <div class="card card-pad stack" [class.card-accent]="t.popular" [class]="t.module" [style.border-color]="t.popular ? 'var(--c-brand)' : null">
            @if (t.popular) { <span class="chip chip-brand self-start">En çok tercih edilen</span> }
            <span class="icon-tile"><svg [lucideIcon]="t.icon"></svg></span>
            <h2>{{ t.name }}</h2>
            <p class="font-display text-3xl font-extrabold">{{ t.units }}</p>
            <p class="text-sm muted">{{ t.text }}</p>
            <a routerLink="/iletisim" [queryParams]="{ konu: t.name }" class="btn" [class.btn-primary]="t.popular" [class.btn-secondary]="!t.popular">Teklif alın</a>
          </div>
        }
      </div>
      <div class="card card-pad grid gap-6 md:grid-cols-2">
        <div class="stack"><h3>Her planda</h3>
          <ul class="grid sm:grid-cols-2 gap-2 text-sm">@for (f of included; track f) { <li class="row gap-2 flex-nowrap items-start"><svg lucideIcon="check" class="size-4 shrink-0 mt-0.5" style="color:var(--c-brand)"></svg>{{ f }}</li> }</ul></div>
        <div class="stack"><h3>Sık sorulanlar</h3>
          @for (q of faq; track q.q) { <details class="p-3 rounded-[var(--r-md)]" style="background:var(--c-surface-2)"><summary class="font-semibold cursor-pointer">{{ q.q }}</summary><p class="text-sm text-2 mt-2">{{ q.a }}</p></details> }</div>
      </div>
    </section>
  `
})
export class PricingPage {
  readonly tiers = [
    { name: 'Apartman', units: '1–25 daire', text: 'Tek bina apartmanlar için.', icon: 'building', module: 'm-structure', popular: false },
    { name: 'Site', units: '26–100 daire', text: 'Birkaç bloklu siteler için.', icon: 'building-complex', module: 'm-finance', popular: true },
    { name: 'Büyük site', units: '101–300 daire', text: 'Personeli olan büyük siteler.', icon: 'layers', module: 'm-payment', popular: false },
    { name: 'Kurumsal', units: '300+ daire', text: 'Yönetim şirketleri ve çoklu siteler.', icon: 'briefcase', module: 'm-report', popular: false }
  ];
  readonly included = ['Sınırsız yönetici, denetçi ve sakin', 'Otomatik aidat ve hatırlatma', 'Banka ekstresi eşleştirme', 'Kartla ödeme (sitenin kendi POS\'u)',
    'Gecikme tazminatı (KMK m.20)', 'Raporlar, Excel ve PDF', 'Mobil uygulama', 'E-posta ve telefon desteği'];
  readonly faq = [
    { q: 'Deneme bitince verilerim ne olur?', a: 'Silinmez. Site salt okunur olur; sakinler ödeme yapmaya devam eder. Planı aldığınızda kaldığınız yerden sürer.' },
    { q: 'Kartla ödemelerde para nereye gider?', a: 'Doğrudan sitenin kendi iyzico ya da PayTR hesabına. OnAl parayı tutmaz.' },
    { q: 'Daire sayım artarsa?', a: 'Bir üst plana geçersiniz; fark gün sayısına göre hesaplanır.' },
    { q: 'Eski kayıtlarımı aktarabilir miyim?', a: 'Daire ve sakin listesini Excel\'den, açılış bakiyelerini hesaplardan girersiniz. Kurulumda yardımcı oluyoruz.' }
  ];
}
