import { CommonModule } from '@angular/common';
import { Component, OnInit, inject, signal, ChangeDetectionStrategy } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { ToasterService } from '../../../core/services/toaster.service';
import { NotificationChannelsService, TextMessagingSettings, TextMessagingStats } from '../../../core/services/notification-channels.service';

/** The platform's single Netgsm account (28.11.2026). Each product decides who gets SMS; Site Takip sets a monthly allowance per site. */
@Component({
  selector: 'app-text-messaging',
  standalone: true,
  imports: [CommonModule, FormsModule],
  changeDetection: ChangeDetectionStrategy.Eager,
  template: `
    <section class="space-y-6">
      <header>
        <h1 class="text-2xl font-bold text-(--ui-text)">SMS (Netgsm)</h1>
        <p class="text-sm text-(--ui-text-muted)">Tüm ürünler için tek OnAl Netgsm hesabı. Sitelerin aylık SMS hakkı Site Takip → Siteler &amp; Paketler'den verilir.</p>
      </header>
      @if (error()) { <div class="rounded-lg bg-(--ui-danger-soft) p-3 text-(--ui-danger)" role="alert">{{ error() }}</div> }
        <div class="grid grid-cols-1 lg:grid-cols-2 gap-6">
          <form class="ui-card p-5 space-y-4" (ngSubmit)="saveSms()">
            <div class="flex items-center justify-between gap-2">
              <div>
                <h2 class="ui-card-title">Netgsm hesabı (tüm siteler için tek hesap)</h2>
                <p class="text-xs muted mt-0.5">SMS'ler bilgilendirme iletisi olarak (İYS filtresi 0) bu hesaptan ve onaylı gönderici adıyla gider.
                  API şifresi Netgsm'de "API Kullanıcısı" türündeki alt kullanıcının şifresidir; şifreli saklanır ve bir daha gösterilmez.</p>
              </div>
              <span class="ui-status" [class]="smsSettings()?.enabled ? 'ui-status--success' : 'ui-status--warning'">{{ smsSettings()?.enabled ? 'Açık' : 'Kapalı' }}</span>
            </div>
            @if (smsSettings(); as cfg) {
              @if (!cfg.sendingSwitchedOn) {
                <div class="p-3 rounded-lg border text-xs" style="border-inline-start: 4px solid var(--ui-warning);">
                  Bu sunucuda SMS gönderimi kapalı (<code>TextMessaging__Enabled</code>). Ayarları kaydedebilirsiniz; gönderim için sunucu ayarı da açılmalı.
                </div>
              }
              <div class="text-xs muted">Gönderebilen ürünler: {{ cfg.products.length ? cfg.products.join(', ') : 'hepsi' }}
                @if (cfg.updatedAt) { · Son değişiklik {{ cfg.updatedAt | date: 'dd.MM.yyyy HH:mm' }} }</div>
            }
            <label class="flex items-center gap-2 text-sm font-bold cursor-pointer">
              <input type="checkbox" name="smsEnabled" [(ngModel)]="smsEnabled" /> SMS gönderimini aç
            </label>
            <div class="grid grid-cols-1 sm:grid-cols-2 gap-4">
              <label class="block space-y-1">
                <span class="text-xs font-bold muted">Kullanıcı adı (abone numarası)</span>
                <input name="smsUser" [(ngModel)]="smsUserCode" inputmode="numeric" placeholder="850xxxxxxx" class="w-full p-2 rounded-lg border" autocomplete="off" />
              </label>
              <label class="block space-y-1">
                <span class="text-xs font-bold muted">Gönderici adı (onaylı başlık)</span>
                <input name="smsSender" [(ngModel)]="smsSender" maxlength="11" placeholder="ONALSITE" class="w-full p-2 rounded-lg border" style="text-transform: uppercase" />
              </label>
            </div>
            <label class="block space-y-1">
              <span class="text-xs font-bold muted">API şifresi</span>
              <input name="smsPassword" type="password" [(ngModel)]="smsPassword" class="w-full p-2 rounded-lg border" autocomplete="new-password"
                [placeholder]="smsSettings()?.passwordSet ? 'Kayıtlı — değiştirmek için yeni şifreyi yazın' : 'Netgsm API kullanıcısının şifresi'" />
            </label>
            <p class="text-xs muted">Açarken hesap ve gönderici adı Netgsm'den doğrulanır (kredi harcamaz). Sitelerin aylık SMS hakkı Site Takip → Siteler &amp; Paketler'den verilir.</p>
            <div class="ui-actions">
              <button type="submit" class="primary" [disabled]="smsBusy()">Kaydet</button>
            </div>
          </form>

          <div class="space-y-6">
            <form class="ui-card p-5 space-y-3" (ngSubmit)="sendSmsTest()">
              <h2 class="ui-card-title">Deneme SMS'i</h2>
              <p class="text-xs muted">Kayıtlı hesapla hemen bir SMS gönderir (1 SMS kredisi harcar).</p>
              <input name="smsTestPhone" [(ngModel)]="smsTestPhone" type="tel" placeholder="05xx xxx xx xx" class="w-full p-2 rounded-lg border" />
              <div class="ui-actions"><button type="submit" class="secondary" [disabled]="smsBusy() || !smsTestPhone.trim()">Gönder</button></div>
            </form>
            @if (smsStats(); as st) {
              <div class="ui-card p-5 space-y-3">
                <h2 class="ui-card-title">Son {{ st.days }} gün</h2>
                <div class="grid grid-cols-4 gap-2 text-center">
                  <div><div class="text-xl font-bold">{{ st.sent }}</div><div class="text-xs muted">Gönderildi</div></div>
                  <div><div class="text-xl font-bold">{{ st.waiting }}</div><div class="text-xs muted">Bekliyor</div></div>
                  <div><div class="text-xl font-bold" [style.color]="st.failed ? 'var(--ui-danger)' : null">{{ st.failed }}</div><div class="text-xs muted">Gitmedi</div></div>
                  <div><div class="text-xl font-bold">{{ st.suppressed }}</div><div class="text-xs muted">Kapalıyken</div></div>
                </div>
                @for (f of st.recentFailures; track $index) {
                  <div class="text-xs border-t pt-2" style="border-color: var(--ui-border);">{{ f.createdAt | date: 'dd.MM HH:mm' }} · {{ f.recipient }} · {{ f.error }}</div>
                }
              </div>
            }
          </div>
        </div>
          </section>
  `
})
export class TextMessagingComponent implements OnInit {
  private readonly service = inject(NotificationChannelsService);
  private readonly toaster = inject(ToasterService);
  readonly smsSettings = signal<TextMessagingSettings | null>(null);
  readonly smsStats = signal<TextMessagingStats | null>(null);
  readonly smsBusy = signal(false);
  readonly error = signal<string | null>(null);
  smsEnabled = false;
  smsUserCode = '';
  smsSender = '';
  smsPassword = '';
  smsTestPhone = '';

  ngOnInit(): void { this.loadSms(); }

  loadSms(): void {
    this.service.textMessaging().subscribe({
      next: s => { this.smsSettings.set(s); this.smsEnabled = s.enabled; this.smsUserCode = s.userCode; this.smsSender = s.senderName; this.smsPassword = ''; },
      error: () => this.error.set('SMS ayarları alınamadı.')
    });
    this.service.textStats().subscribe({ next: s => this.smsStats.set(s), error: () => this.smsStats.set(null) });
  }

  saveSms(): void {
    this.smsBusy.set(true);
    this.error.set(null);
    this.service.saveTextMessaging({ enabled: this.smsEnabled, userCode: this.smsUserCode.trim(), senderName: this.smsSender.trim(), password: this.smsPassword.trim() || null })
      .subscribe({
        next: s => { this.smsBusy.set(false); this.smsSettings.set(s); this.smsEnabled = s.enabled; this.smsPassword = ''; this.toaster.success(s.enabled ? 'Netgsm hesabı doğrulandı, SMS açık.' : 'SMS ayarları kaydedildi (kapalı).'); },
        error: err => { this.smsBusy.set(false); this.toaster.error(err?.error?.message ?? 'SMS ayarları kaydedilemedi.'); }
      });
  }

  sendSmsTest(): void {
    this.smsBusy.set(true);
    this.error.set(null);
    this.service.testText(this.smsTestPhone.trim()).subscribe({
      next: r => { this.smsBusy.set(false); this.toaster.success(`Deneme SMS'i gönderildi (Netgsm iş no: ${r.providerMessageId ?? '—'}).`); this.loadSms(); },
      error: err => { this.smsBusy.set(false); this.toaster.error(err?.error?.message ?? "Deneme SMS'i gönderilemedi."); }
    });
  }
}
