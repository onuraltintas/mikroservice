import { Component, effect, inject, input, signal, ChangeDetectionStrategy } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { LucideDynamicIcon } from '@lucide/angular';
import { ApiService } from '../../core/api.service';
import { CompanyService } from '../../core/company.service';
import { ContentService } from '../../core/content.service';
import { contactJsonLd } from '../../core/public-seo';
import { RecaptchaService } from '../../core/recaptcha.service';
import { SeoService } from '../../core/seo.service';
import { errorText } from '../../core/session.service';
import { ToastService } from '../../core/toast.service';

@Component({
  selector: 'app-contact',
  imports: [FormsModule, LucideDynamicIcon, RouterLink],
  changeDetection: ChangeDetectionStrategy.Eager,
  template: `
    <section class="max-w-5xl mx-auto px-4 py-14 grid gap-8 lg:grid-cols-[1fr_1.2fr] page">
      <div class="stack">
        <h1 class="!text-4xl">{{ c().contact.title }}</h1>
        <p class="muted text-lg">{{ c().contact.text }}</p>
        @if (company.info(); as c) {
          <div class="stack mt-4">
            @if (c.phone) { <a class="card p-4 row" [href]="company.tel(c.phone)" style="text-decoration:none;color:inherit"><span class="icon-tile m-payment"><svg lucideIcon="phone"></svg></span><span><span class="block text-sm muted">Telefon</span><span class="font-bold">{{ c.phone }}</span></span></a> }
            @if (c.whatsApp) { <a class="card p-4 row" [href]="company.whatsApp(c.whatsApp)" target="_blank" rel="noopener" style="text-decoration:none;color:inherit"><span class="icon-tile m-member"><svg lucideIcon="message-circle"></svg></span><span><span class="block text-sm muted">WhatsApp</span><span class="font-bold">Mesaj gönderin</span></span></a> }
            @if (c.email) { <a class="card p-4 row" [href]="'mailto:' + c.email" style="text-decoration:none;color:inherit"><span class="icon-tile m-notice"><svg lucideIcon="mail"></svg></span><span><span class="block text-sm muted">E-posta</span><span class="font-bold">{{ c.email }}</span></span></a> }
            @if (c.address) { <div class="card p-4 row"><span class="icon-tile m-structure"><svg lucideIcon="map-pin"></svg></span><span><span class="block text-sm muted">Adres</span><span class="font-bold">{{ c.address }}{{ c.city ? ', ' + c.city : '' }}</span></span></div> }
            @if (c.workingHours) { <p class="text-sm muted row gap-2"><svg lucideIcon="clock" class="size-4"></svg>{{ c.workingHours }}</p> }
          </div>
        }
      </div>
      <div class="card card-pad stack">
        @if (sent()) {
          <div class="text-center stack items-center py-10"><span class="icon-tile" style="width:4rem;height:4rem;border-radius:20px;animation:pop var(--d-slow) var(--ease)"><svg lucideIcon="circle-check"></svg></span>
            <h2>{{ c().contact.sentTitle }}</h2><p class="muted">{{ c().contact.sentText }}</p></div>
        } @else {
          <div class="grid sm:grid-cols-2 gap-3">
            <div class="field"><label for="cn">Ad soyad</label><input id="cn" class="input" [(ngModel)]="name" autocomplete="name" /></div>
            <div class="field"><label for="cp">Telefon</label><input id="cp" class="input" type="tel" [(ngModel)]="phone" autocomplete="tel" /></div>
            <div class="field sm:col-span-2"><label for="ce">E-posta</label><input id="ce" class="input" type="email" [(ngModel)]="email" autocomplete="email" /></div>
            <div class="field"><label for="cs">Site / apartman adı</label><input id="cs" class="input" [(ngModel)]="site" /></div>
            <div class="field"><label for="cu">Daire sayısı</label><input id="cu" class="input" type="number" min="1" [(ngModel)]="units" /></div>
          </div>
          <div class="field"><label for="cm">Mesajınız</label><textarea id="cm" class="textarea" rows="5" maxlength="2000" [(ngModel)]="message"></textarea></div>
          <!-- Not for people: bots fill every field (28.11.2026). -->
          <div aria-hidden="true" style="position:absolute;left:-10000px;width:1px;height:1px;overflow:hidden"><label for="cw">Web siteniz</label><input id="cw" tabindex="-1" autocomplete="off" [(ngModel)]="website" /></div>
          <p class="hint">Bilgileriniz yalnız size dönüş yapmak için kullanılır (<a routerLink="/yasal/kvkk">KVKK aydınlatma metni</a>). Bu form Google reCAPTCHA ile korunur.</p>
          <button class="btn btn-primary" (click)="send()" [disabled]="busy() || !name.trim() || !email.includes('@') || !message.trim()"><svg lucideIcon="send"></svg>Gönder</button>
        }
      </div>
    </section>
  `
})
export class ContactPage {
  readonly company = inject(CompanyService);
  readonly c = inject(ContentService).content;
  private readonly contentService = inject(ContentService);
  private readonly seo = inject(SeoService);
  private readonly recaptcha = inject(RecaptchaService);
  private readonly api = inject(ApiService);
  private readonly toast = inject(ToastService);
  readonly konu = input<string>();
  readonly sent = signal(false);
  readonly busy = signal(false);
  name = ''; phone = ''; email = ''; site = ''; units: number | null = null; message = ''; website = '';
  constructor() {
    this.company.load();
    this.contentService.load();
    effect(() => {
      const c = this.c();
      this.seo.set({ title: c.seo.contact.title, description: c.seo.contact.description, path: '/iletisim', index: true, jsonLd: contactJsonLd(c) });
    });
    queueMicrotask(() => { if (this.konu()) this.message = `${this.konu()} planı için teklif almak istiyorum.`; }); }

  async send(): Promise<void> {
    if (this.busy()) return;
    this.busy.set(true);
    let captchaToken: string | null;
    try { captchaToken = await this.recaptcha.token('site_takip_contact'); }
    catch (e) { this.busy.set(false); this.toast.error(e instanceof Error ? e.message : 'Güvenlik doğrulaması tamamlanamadı.'); return; }
    this.api.sendInquiry({ fullName: this.name.trim(), email: this.email.trim(), phoneNumber: this.phone.trim() || null, propertyName: this.site.trim() || null,
      estimatedUnitCount: this.units ? +this.units : null, message: this.message.trim(), captchaToken, website: this.website || null }).subscribe({
      next: () => { this.busy.set(false); this.sent.set(true); }, error: e => { this.busy.set(false); this.toast.error(errorText(e)); }
    });
  }
}
