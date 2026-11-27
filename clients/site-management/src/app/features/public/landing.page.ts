import { Component, inject } from '@angular/core';
import { RouterLink } from '@angular/router';
import { LucideDynamicIcon } from '@lucide/angular';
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
  template: `
    <section class="hero-bg">
      <div class="max-w-6xl mx-auto px-4 pt-14 pb-20 grid gap-12 lg:grid-cols-[1.1fr_1fr] items-center">
        <div class="stack gap-6 page">
          <span class="chip chip-brand self-start"><svg lucideIcon="sparkles" class="size-3.5"></svg>30 gün ücretsiz, kart gerekmez</span>
          <h1 class="!text-[clamp(2rem,1.4rem+2.6vw,3.4rem)] leading-[1.08]">Aidattan rapora, <span style="color:var(--c-brand)">sitenizin tüm işleri</span> tek yerde.</h1>
          <p class="text-lg text-2 max-w-xl">Aidatlar her ay kendiliğinden borçlandırılır, ödemeler banka ekstresinden eşleşir, sakinler kartla ya da havaleyle öder. Yönetici, kat maliki, kiracı ve denetçi; herkes yalnız kendi işini görür.</p>
          <div class="row">
            <a [routerLink]="session.signedIn() ? '/panel' : '/kayit'" class="btn btn-primary !min-h-12 !px-6 text-base">{{ session.signedIn() ? 'Panele git' : 'Ücretsiz başlayın' }}<svg lucideIcon="arrow-right"></svg></a>
            <a routerLink="/iletisim" class="btn btn-secondary !min-h-12 !px-6 text-base"><svg lucideIcon="headset"></svg>Demo isteyin</a>
          </div>
          <div class="row text-sm muted gap-5"><span class="row gap-1.5"><svg lucideIcon="shield-check" class="size-4" style="color:var(--c-brand)"></svg>KVKK uyumlu</span>
            <span class="row gap-1.5"><svg lucideIcon="scale" class="size-4" style="color:var(--c-brand)"></svg>KMK m.20 gecikme hesabı</span><span class="row gap-1.5"><svg lucideIcon="smartphone" class="size-4" style="color:var(--c-brand)"></svg>Web ve mobil</span></div>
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
      <div class="text-center max-w-2xl mx-auto stack"><h2 class="!text-3xl font-extrabold">Yöneticinin iş yükünü alır, sakine şeffaflık verir</h2>
        <p class="muted">Türkiye'deki apartman ve sitelerin gerçek işleyişine göre: Kat Mülkiyeti Kanunu, kiracı-malik ayrımı, bankaların ekstre biçimleri.</p></div>
      <div class="grid gap-4 sm:grid-cols-2 lg:grid-cols-4 stagger">
        @for (f of features; track f.title) {
          <div class="card card-pad feature card-hover" [class]="f.module">
            <span class="icon-tile"><svg [lucideIcon]="f.icon"></svg></span><h3>{{ f.title }}</h3><p class="text-sm text-2">{{ f.text }}</p>
          </div>
        }
      </div>
    </section>

    <section style="background:var(--c-surface)" class="border-y" [style.border-color]="'var(--c-border)'">
      <div class="max-w-6xl mx-auto px-4 py-16 grid gap-10 lg:grid-cols-3">
        @for (r of roles; track r.title) {
          <div class="stack" [class]="r.module">
            <span class="icon-tile" style="width:3.25rem;height:3.25rem;border-radius:16px"><svg [lucideIcon]="r.icon"></svg></span>
            <h3 class="text-xl">{{ r.title }}</h3>
            <ul class="stack gap-2 text-sm text-2">@for (i of r.items; track i) { <li class="row gap-2 items-start flex-nowrap"><svg lucideIcon="check" class="size-4 shrink-0 mt-0.5" style="color:var(--accent)"></svg>{{ i }}</li> }</ul>
          </div>
        }
      </div>
    </section>

    <section class="max-w-6xl mx-auto px-4 py-16">
      <div class="text-center stack max-w-xl mx-auto"><h2 class="!text-3xl font-extrabold">Üç adımda hazır</h2></div>
      <div class="grid gap-4 md:grid-cols-3 mt-8 stagger">
        @for (s of steps; track s.title; let i = $index) {
          <div class="card card-pad stack"><span class="font-display text-4xl font-extrabold" style="color:var(--c-brand-2)">{{ i + 1 }}</span><h3>{{ s.title }}</h3><p class="text-sm text-2">{{ s.text }}</p></div>
        }
      </div>
    </section>

    <section class="max-w-6xl mx-auto px-4 pb-4">
      <div class="card card-pad text-center stack items-center py-12" style="background:linear-gradient(135deg,var(--c-brand),var(--c-brand-strong));border:0;color:#fff">
        <h2 class="!text-white !text-3xl font-extrabold">Sitenizi bugün taşıyın</h2>
        <p class="opacity-90 max-w-lg">Excel'deki daire ve sakin listenizi aktarın, ilk aidatı yazın. Kurulumda yardım isterseniz arayın.</p>
        <div class="row justify-center"><a routerLink="/kayit" class="btn !min-h-12 !px-6" style="background:#fff;color:var(--c-brand-strong)">30 gün ücretsiz dene</a>
          <a routerLink="/fiyatlar" class="btn !min-h-12 !px-6" style="background:rgb(255 255 255 / .15);color:#fff">Fiyatlar</a></div>
      </div>
    </section>
  `
})
export class LandingPage {
  readonly session = inject(SessionService);
  readonly features = [
    { icon: 'repeat', title: 'Otomatik aidat', text: 'Aylık plan bir kez kurulur; her dönem kendiliğinden borçlandırılır. Arsa payı, m², eşit ya da katsayıyla dağıtım.', module: 'm-finance' },
    { icon: 'file-spreadsheet', title: 'Banka ekstresi', text: 'Excel, CSV ya da MT940 yükleyin; ödeme kodu, IBAN ve isimden eşleşir, öğrendiği kuralları hatırlar.', module: 'm-payment' },
    { icon: 'credit-card', title: 'Kartla ödeme', text: 'Sitenin kendi iyzico ya da PayTR hesabı; para doğrudan siteye. Komisyonu sakine yansıtma seçeneği.', module: 'm-payment' },
    { icon: 'bell-ring', title: 'Hatırlatmalar', text: 'Vadeden önce, vade gününde ve gecikmede telefon bildirimi ve e-posta. Kiracı geciktirince malike de haber.', module: 'm-notice' },
    { icon: 'percent', title: 'Gecikme tazminatı', text: 'KMK m.20\'ye uygun, bileşik olmayan, gün bazlı hesap; açıp kapatmak ve oranı yöneticinin elinde.', module: 'm-ticket' },
    { icon: 'chart-column', title: 'Denetime hazır', text: 'Gelir-gider, mizan, bütçe-gerçekleşen, belgesiz giderler; tek tıkla denetim raporu PDF ve Excel.', module: 'm-report' },
    { icon: 'megaphone', title: 'Duyuru ve mesaj', text: 'Bloklara, borçlulara ya da kiracılara hedefli mesaj; zamanlama ve okunma takibi.', module: 'm-announce' },
    { icon: 'shield-check', title: 'Değiştirilemez defter', text: 'Kayıt silinmez, iptal kaydıyla düzeltilir. Dönem kilidi; her işlem kim tarafından yapıldığıyla saklanır.', module: 'm-structure' }
  ];
  readonly roles = [
    { title: 'Site yöneticisi', icon: 'briefcase', module: 'm-finance', items: ['Toplu ve otomatik borçlandırma', 'Tahsilat, makbuz, ekstre eşleştirme', 'IBAN, kart ve gecikme ayarları', 'Sakinlere hedefli bildirim'] },
    { title: 'Kat maliki ve kiracı', icon: 'house', module: 'm-payment', items: ['Kendi borçlarını ve makbuzlarını görür', 'Kartla öder ya da havale bildirir', 'Duyurular ve arıza talepleri', 'Komşunun borcunu asla görmez'] },
    { title: 'Denetçi ve kurul', icon: 'shield-check', module: 'm-report', items: ['Yalnız raporları görür', 'Gelir-gider, mizan, bütçe', 'Belgesiz gider ve iptal listeleri', 'İmzaya hazır denetim raporu'] }
  ];
  readonly steps = [
    { title: 'Sitenizi kurun', text: 'Bloklar, daireler ve banka hesabı. Daire ve sakin listesini Excel\'den aktarın.' },
    { title: 'Aidat planını oluşturun', text: 'Tutarı ve son ödeme gününü bir kez girin; her ay kendiliğinden yazılsın.' },
    { title: 'Sakinleri davet edin', text: 'Davet e-postası ya da katılım koduyla sakinler kendi borçlarını görür ve öder.' }
  ];
}
