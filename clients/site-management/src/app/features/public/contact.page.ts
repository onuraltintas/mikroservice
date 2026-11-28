import { Component, inject, input, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { LucideDynamicIcon } from '@lucide/angular';
import { ApiService } from '../../core/api.service';
import { CompanyService } from '../../core/company.service';
import { errorText } from '../../core/session.service';
import { ToastService } from '../../core/toast.service';

@Component({
  selector: 'app-contact',
  imports: [FormsModule, LucideDynamicIcon],
  template: `
    <section class="max-w-5xl mx-auto px-4 py-14 grid gap-8 lg:grid-cols-[1fr_1.2fr] page">
      <div class="stack">
        <h1 class="!text-4xl">Konuşalım</h1>
        <p class="muted text-lg">Demo, fiyat teklifi ya da kurulum desteği için yazın; aynı gün dönüyoruz.</p>
        @if (company.info(); as c) {
          <div class="stack mt-4">
            @if (c.phone) { <a class="card p-4 row" [href]="company.tel(c.phone)" style="text-decoration:none;color:inherit"><span class="icon-tile m-payment"><svg lucideIcon="phone"></svg></span><span><span class="block text-sm muted">Telefon</span><span class="font-bold">{{ c.phone }}</span></span></a> }
            @if (c.whatsApp) { <a class="card p-4 row" [href]="'https://wa.me/' + c.whatsApp" target="_blank" rel="noopener" style="text-decoration:none;color:inherit"><span class="icon-tile m-member"><svg lucideIcon="message-circle"></svg></span><span><span class="block text-sm muted">WhatsApp</span><span class="font-bold">Mesaj gönderin</span></span></a> }
            @if (c.email) { <a class="card p-4 row" [href]="'mailto:' + c.email" style="text-decoration:none;color:inherit"><span class="icon-tile m-notice"><svg lucideIcon="mail"></svg></span><span><span class="block text-sm muted">E-posta</span><span class="font-bold">{{ c.email }}</span></span></a> }
            @if (c.address) { <div class="card p-4 row"><span class="icon-tile m-structure"><svg lucideIcon="map-pin"></svg></span><span><span class="block text-sm muted">Adres</span><span class="font-bold">{{ c.address }}{{ c.city ? ', ' + c.city : '' }}</span></span></div> }
            @if (c.workingHours) { <p class="text-sm muted row gap-2"><svg lucideIcon="clock" class="size-4"></svg>{{ c.workingHours }}</p> }
          </div>
        }
      </div>
      <div class="card card-pad stack">
        @if (sent()) {
          <div class="text-center stack items-center py-10"><span class="icon-tile" style="width:4rem;height:4rem;border-radius:20px;animation:pop var(--d-slow) var(--ease)"><svg lucideIcon="circle-check"></svg></span>
            <h2>Mesajınız ulaştı</h2><p class="muted">En kısa sürede size dönüyoruz.</p></div>
        } @else {
          <div class="grid sm:grid-cols-2 gap-3">
            <div class="field"><label for="cn">Ad soyad</label><input id="cn" class="input" [(ngModel)]="name" autocomplete="name" /></div>
            <div class="field"><label for="cp">Telefon</label><input id="cp" class="input" type="tel" [(ngModel)]="phone" autocomplete="tel" /></div>
            <div class="field sm:col-span-2"><label for="ce">E-posta</label><input id="ce" class="input" type="email" [(ngModel)]="email" autocomplete="email" /></div>
            <div class="field"><label for="cs">Site / apartman adı</label><input id="cs" class="input" [(ngModel)]="site" /></div>
            <div class="field"><label for="cu">Daire sayısı</label><input id="cu" class="input" type="number" min="1" [(ngModel)]="units" /></div>
          </div>
          <div class="field"><label for="cm">Mesajınız</label><textarea id="cm" class="textarea" rows="5" [(ngModel)]="message"></textarea></div>
          <p class="hint">Bilgileriniz yalnız size dönüş yapmak için kullanılır (KVKK aydınlatma metni).</p>
          <button class="btn btn-primary" (click)="send()" [disabled]="busy() || !name.trim() || !email.includes('@') || !message.trim()"><svg lucideIcon="send"></svg>Gönder</button>
        }
      </div>
    </section>
  `
})
export class ContactPage {
  readonly company = inject(CompanyService);
  private readonly api = inject(ApiService);
  private readonly toast = inject(ToastService);
  readonly konu = input<string>();
  readonly sent = signal(false);
  readonly busy = signal(false);
  name = ''; phone = ''; email = ''; site = ''; units: number | null = null; message = '';
  constructor() { this.company.load(); queueMicrotask(() => { if (this.konu()) this.message = `${this.konu()} planı için teklif almak istiyorum.`; }); }

  send(): void {
    this.busy.set(true);
    this.api.sendInquiry({ fullName: this.name.trim(), email: this.email.trim(), phoneNumber: this.phone.trim() || null, propertyName: this.site.trim() || null,
      estimatedUnitCount: this.units ? +this.units : null, message: this.message.trim() }).subscribe({
      next: () => { this.busy.set(false); this.sent.set(true); }, error: e => { this.busy.set(false); this.toast.error(errorText(e)); }
    });
  }
}
