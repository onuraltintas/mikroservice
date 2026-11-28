import { CommonModule } from '@angular/common';
import { Component, OnInit, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { finalize } from 'rxjs';
import {
  AdminCmsSection,
  AdminPropertyItem,
  ContactInquiryItem,
  PushProviderConfig,
  SiteCompanyProfile,
  SiteManagementAdminOverview,
  SiteManagementAdminService,
  TextMessagingSettings,
  TextMessagingStats
} from './site-management-admin.service';

type AdminTab = 'overview' | 'properties' | 'company' | 'cms' | 'inquiries' | 'push' | 'sms';

const COMPANY_FIELDS: { key: keyof SiteCompanyProfile; label: string; type?: string; wide?: boolean }[] = [
  { key: 'brandName', label: 'Marka adı' }, { key: 'legalName', label: 'Ticari unvan', wide: true }, { key: 'domain', label: 'Alan adı' },
  { key: 'companyWebsite', label: 'Şirket sitesi (https://)' }, { key: 'phone', label: 'Telefon' }, { key: 'secondaryPhone', label: 'İkinci telefon' },
  { key: 'whatsApp', label: 'WhatsApp (90…)' }, { key: 'email', label: 'E-posta', type: 'email' }, { key: 'supportEmail', label: 'Destek e-postası', type: 'email' },
  { key: 'address', label: 'Adres', wide: true }, { key: 'city', label: 'İl' }, { key: 'workingHours', label: 'Çalışma saatleri' },
  { key: 'taxOffice', label: 'Vergi dairesi' }, { key: 'taxNumber', label: 'Vergi no' }, { key: 'mersisNumber', label: 'MERSİS no' }, { key: 'kepAddress', label: 'KEP adresi' },
  { key: 'logoUrl', label: 'Logo (https://)', wide: true }, { key: 'logoDarkUrl', label: 'Koyu zemin logosu (https://)', wide: true }, { key: 'faviconUrl', label: 'Favicon (https://)' },
  { key: 'instagram', label: 'Instagram (https://)' }, { key: 'linkedIn', label: 'LinkedIn (https://)' }, { key: 'x', label: 'X (https://)' },
  { key: 'youTube', label: 'YouTube (https://)' }, { key: 'facebook', label: 'Facebook (https://)' }
];

@Component({
  selector: 'app-site-management-admin',
  standalone: true,
  imports: [CommonModule, FormsModule],
  template: `
    <section class="ui-page space-y-6" aria-labelledby="site-admin-title">
      <header class="ui-page-header">
        <div>
          <p class="text-xs font-bold uppercase tracking-wider" style="color: var(--ui-brand);">ÜRÜN OPERASYONLARI · ONAL SİTE TAKİP</p>
          <h1 id="site-admin-title" class="ui-page-title">OnAl Site Takip</h1>
          <p class="ui-page-description">
            OnAl Site Takip yönetimi: tüm siteler, abonelik ve daire sınırları, şirket bilgileri, ana sayfa içerikleri, demo talepleri, push ve SMS (Netgsm) ayarı.
          </p>
        </div>
        <button type="button" class="primary" (click)="refreshCurrent()" [disabled]="loading()">Yenile</button>
      </header>

      <!-- Tabs -->
      <nav class="flex flex-wrap gap-2 border-b pb-3" style="border-color: var(--ui-border);">
        <button type="button" [class]="tab() === 'overview' ? 'primary' : 'secondary'" (click)="switchTab('overview')">Genel Bakış</button>
        <button type="button" [class]="tab() === 'properties' ? 'primary' : 'secondary'" (click)="switchTab('properties')">Siteler &amp; Paketler</button>
        <button type="button" [class]="tab() === 'company' ? 'primary' : 'secondary'" (click)="switchTab('company')">Şirket bilgileri</button>
        <button type="button" [class]="tab() === 'cms' ? 'primary' : 'secondary'" (click)="switchTab('cms')">Ana Sayfa (CMS)</button>
        <button type="button" [class]="tab() === 'inquiries' ? 'primary' : 'secondary'" (click)="switchTab('inquiries')">Demo Talepleri</button>
        <button type="button" [class]="tab() === 'push' ? 'primary' : 'secondary'" (click)="switchTab('push')">Push &amp; Firebase (FCM)</button>
        <button type="button" [class]="tab() === 'sms' ? 'primary' : 'secondary'" (click)="switchTab('sms')">SMS (Netgsm)</button>
      </nav>

      @if (feedback()) {
        <div class="ui-card p-3.5 text-sm font-semibold" style="border-inline-start: 4px solid var(--ui-success);">
          {{ feedback() }}
        </div>
      }

      @if (error()) {
        <div class="ui-card p-4" role="alert" style="border-inline-start: 4px solid var(--ui-danger);">
          <p class="font-semibold">{{ error() }}</p>
        </div>
      }

      <!-- TAB 1: OVERVIEW -->
      @if (tab() === 'overview' && overview(); as data) {
        <div class="grid grid-cols-1 sm:grid-cols-2 lg:grid-cols-4 gap-4">
          <article class="ui-card p-5">
            <h2 class="text-sm font-bold muted">Toplam Site / Apartman</h2>
            <p class="text-2xl font-extrabold mt-2">{{ data.propertyCount | number }}</p>
            <p class="text-xs muted mt-1">{{ data.apartmentCount }} apartman · {{ data.complexCount }} site</p>
          </article>
          <article class="ui-card p-5">
            <h2 class="text-sm font-bold muted">Etkin Bağımsız Bölüm</h2>
            <p class="text-2xl font-extrabold mt-2">{{ data.activeUnitCount | number }}</p>
          </article>
          <article class="ui-card p-5">
            <h2 class="text-sm font-bold muted">Etkin Üyelik / Rol</h2>
            <p class="text-2xl font-extrabold mt-2">{{ data.activeMembershipCount | number }}</p>
          </article>
          <article class="ui-card p-5">
            <h2 class="text-sm font-bold muted">CMS Bölümü &amp; Bekleyen Talep</h2>
            <p class="text-2xl font-extrabold mt-2">{{ data.publishedCmsSectionCount }} · {{ data.pendingInquiryCount }}</p>
          </article>
        </div>
      }

      <!-- TAB 2: PROPERTIES & PLAN / VIEW-AS -->
      @if (tab() === 'properties') {
        <div class="ui-table-wrap">
          <table>
            <thead>
              <tr>
                <th>Site / Apartman</th>
                <th>Tür</th>
                <th>Daire / Limit</th>
                <th>Paket</th>
                <th>KMK %</th>
                <th>SMS (bu ay)</th>
                <th>Durum</th>
                <th>İşlemler</th>
              </tr>
            </thead>
            <tbody>
              @for (item of properties(); track item.id) {
                <tr>
                  <td>
                    <div class="font-bold">{{ item.name }}</div>
                    <div class="text-xs muted">{{ item.city || '—' }} {{ item.district ? '/ ' + item.district : '' }}</div>
                  </td>
                  <td>{{ propertyTypeLabel(item.propertyType) }}</td>
                  <td>{{ item.activeUnitCount }} / {{ item.unitCapacityLimit }}</td>
                  <td>{{ item.planName || 'Standart' }}<div class="text-xs muted">{{ planText(item) }}</div></td>
                  <td>%{{ item.monthlyLateFeePercent }}</td>
                  <td>{{ item.smsMonthlyLimit ? (item.smsUsedThisMonth ?? 0) + ' / ' + item.smsMonthlyLimit : '—' }}</td>
                  <td>
                    <span class="ui-status" [class]="item.status === 1 ? 'ui-status--success' : 'ui-status--warning'">
                      {{ item.status === 1 ? 'Aktif' : 'Askıda' }}
                    </span>
                  </td>
                  <td>
                    <div class="flex flex-wrap gap-1.5">
                      <button type="button" class="secondary" (click)="selectProperty(item)">Plan/Ayar</button>
                    </div>
                  </td>
                </tr>
              } @empty {
                <tr><td colspan="8" class="empty">Henüz kayıtlı site veya apartman yok.</td></tr>
              }
            </tbody>
          </table>
        </div>

        @if (editingProperty(); as prop) {
          <form class="ui-card p-5 space-y-4" (ngSubmit)="savePropertyPlan()">
            <h2 class="ui-card-title">{{ prop.name }} — Plan, Limit ve KMK Ayarları</h2>
            <div class="grid grid-cols-1 sm:grid-cols-2 lg:grid-cols-4 gap-4">
              <label class="block space-y-1">
                <span class="text-xs font-bold muted">Paket Adı</span>
                <input name="planName" [(ngModel)]="editPlanName" class="w-full p-2 rounded-lg border" />
              </label>
              <label class="block space-y-1">
                <span class="text-xs font-bold muted">Daire Kapasite Limiti</span>
                <input name="unitLimit" type="number" min="1" [(ngModel)]="editUnitLimit" class="w-full p-2 rounded-lg border" />
              </label>
              <label class="block space-y-1">
                <span class="text-xs font-bold muted">KMK Gecikme Oranı (%)</span>
                <input name="lateFee" type="number" step="0.5" min="0" [(ngModel)]="editLateFee" class="w-full p-2 rounded-lg border" />
              </label>
              <label class="block space-y-1">
                <span class="text-xs font-bold muted">Durum</span>
                <select name="status" [(ngModel)]="editStatus" class="w-full p-2 rounded-lg border">
                  <option [ngValue]="1">Aktif</option>
                  <option [ngValue]="2">Askıya Alınmış</option>
                </select>
              </label>
              <label class="block space-y-1">
                <span class="text-xs font-bold muted">Elle verilen plan bitişi (boş = yok)</span>
                <input name="planEnds" type="date" [(ngModel)]="editPlanEnds" class="w-full p-2 rounded-lg border" />
              </label>
              <label class="block space-y-1">
                <span class="text-xs font-bold muted">Deneme bitişi (boş = yok)</span>
                <input name="trialEnds" type="date" [(ngModel)]="editTrialEnds" class="w-full p-2 rounded-lg border" />
              </label>
              <label class="block space-y-1">
                <span class="text-xs font-bold muted">Aylık SMS hakkı (0 = SMS yok)</span>
                <input name="smsLimit" type="number" min="0" step="50" [(ngModel)]="editSmsLimit" class="w-full p-2 rounded-lg border" />
                <span class="text-xs muted">Bu ay kullanılan: {{ prop.smsUsedThisMonth ?? 0 }}</span>
              </label>
            </div>
            <p class="text-xs muted">Sıra: elle verilen plan → deneme → abonelik servisi (billing). Plan da deneme de bitmişse site yönetimi salt okunur olur; sakinler ödemeye devam eder.</p>
            <div class="ui-actions">
              <button type="button" class="secondary" (click)="editingProperty.set(null)">Vazgeç</button>
              <button type="submit" class="primary">Kaydet</button>
            </div>
          </form>
        }
      }

      @if (tab() === 'company') {
        @if (company(); as c) {
          <form class="ui-card p-5 space-y-4" (ngSubmit)="saveCompany()">
            <h2 class="ui-card-title">OnAl Site Takip — şirket bilgileri</h2>
            <p class="text-sm muted">onalsitetakip.com alt bilgisinde, iletişim sayfasında, yasal metinlerde ve e-postalarda kullanılır.</p>
            <div class="grid grid-cols-1 sm:grid-cols-2 lg:grid-cols-3 gap-4">
              @for (f of companyFields; track f.key) {
                <label class="block space-y-1" [class.lg:col-span-2]="f.wide">
                  <span class="text-xs font-bold muted">{{ f.label }}</span>
                  <input [name]="f.key" [type]="f.type ?? 'text'" [(ngModel)]="$any(c)[f.key]" class="w-full p-2 rounded-lg border" />
                </label>
              }
            </div>
            @if (c.logoUrl) { <img [src]="c.logoUrl" alt="Logo önizleme" class="h-12" /> }
            <div class="ui-actions"><button type="submit" class="primary">Kaydet</button></div>
          </form>
        }
      }

      <!-- TAB 3: CMS MANAGEMENT -->
      @if (tab() === 'cms') {
        <div class="grid grid-cols-1 lg:grid-cols-2 gap-6">
          <div class="ui-card p-5 space-y-3">
            <h2 class="ui-card-title">Yayınlanan Ana Sayfa Bölümleri</h2>
            @for (sec of cmsSections(); track sec.id) {
              <div class="p-3 rounded-xl border flex items-center justify-between gap-3" style="border-color: var(--ui-border);">
                <div>
                  <div class="font-bold">{{ sec.title }} <span class="text-xs muted">({{ sec.sectionKey }})</span></div>
                  <div class="text-xs muted">{{ sec.subtitle || 'Alt başlık yok' }}</div>
                </div>
                <div class="flex items-center gap-2">
                  <span class="ui-status" [class]="sec.isPublished ? 'ui-status--success' : 'ui-status--warning'">
                    {{ sec.isPublished ? 'Yayında' : 'Taslak' }}
                  </span>
                  <button type="button" class="secondary" (click)="editCms(sec)">Düzenle</button>
                </div>
              </div>
            } @empty {
              <p class="muted text-sm">Henüz CMS bölümü eklenmedi. Sağdaki formdan Hero, Duyuru Bandı veya SSS ekleyebilirsiniz.</p>
            }
          </div>

          <form class="ui-card p-5 space-y-4" (ngSubmit)="saveCms()">
            <h2 class="ui-card-title">CMS Bölümü Ekle / Güncelle</h2>
            <div class="grid grid-cols-1 sm:grid-cols-2 gap-3">
              <label class="block space-y-1">
                <span class="text-xs font-bold muted">Bölüm Anahtarı</span>
                <select name="cmsKey" [(ngModel)]="cmsKey" class="w-full p-2 rounded-lg border">
                  <option value="announcement">announcement (Üst Duyuru Bandı)</option>
                  <option value="hero">hero (Ana Vitrin)</option>
                  <option value="features">features (Özellik Kartları)</option>
                  <option value="faq">faq (Sıkça Sorulan Sorular)</option>
                </select>
              </label>
              <label class="block space-y-1">
                <span class="text-xs font-bold muted">Sıra</span>
                <input name="cmsOrder" type="number" [(ngModel)]="cmsOrder" class="w-full p-2 rounded-lg border" />
              </label>
            </div>
            <label class="block space-y-1">
              <span class="text-xs font-bold muted">Başlık</span>
              <input name="cmsTitle" [(ngModel)]="cmsTitle" required class="w-full p-2 rounded-lg border" placeholder="Örn. Aidat, Harcama ve Şeffaf Denetim Tek Ekranda" />
            </label>
            <label class="block space-y-1">
              <span class="text-xs font-bold muted">Alt Başlık</span>
              <input name="cmsSubtitle" [(ngModel)]="cmsSubtitle" class="w-full p-2 rounded-lg border" />
            </label>
            <label class="block space-y-1">
              <span class="text-xs font-bold muted">Ek İçerik (JSON)</span>
              <textarea name="cmsPayload" rows="4" [(ngModel)]="cmsPayload" class="w-full p-2 rounded-lg border font-mono text-xs"></textarea>
            </label>
            <label class="flex items-center gap-2 text-sm font-semibold">
              <input type="checkbox" name="cmsPublished" [(ngModel)]="cmsPublished" />
              Ana sayfada yayında olsun
            </label>
            <div class="ui-actions">
              <button type="submit" class="primary">CMS Bölümünü Kaydet</button>
            </div>
          </form>
        </div>
      }

      <!-- TAB 4: INQUIRIES -->
      @if (tab() === 'inquiries') {
        <div class="ui-table-wrap">
          <table>
            <thead>
              <tr>
                <th>Ad Soyad / İletişim</th>
                <th>Site / Daire</th>
                <th>Mesaj</th>
                <th>Durum</th>
                <th></th>
              </tr>
            </thead>
            <tbody>
              @for (inq of inquiries(); track inq.id) {
                <tr>
                  <td>
                    <div class="font-bold">{{ inq.fullName }}</div>
                    <div class="text-xs muted">{{ inq.email }} {{ inq.phoneNumber ? '· ' + inq.phoneNumber : '' }}</div>
                  </td>
                  <td>{{ inq.propertyName || '—' }} {{ inq.estimatedUnitCount ? '(' + inq.estimatedUnitCount + ' daire)' : '' }}</td>
                  <td class="text-sm">{{ inq.message }}</td>
                  <td>
                    <span class="ui-status" [class]="inq.isReviewed ? 'ui-status--success' : 'ui-status--warning'">
                      {{ inq.isReviewed ? 'İncelendi' : 'Bekliyor' }}
                    </span>
                  </td>
                  <td>
                    @if (!inq.isReviewed) {
                      <button type="button" class="secondary" (click)="markReviewed(inq.id)">İncelendi İşaretle</button>
                    }
                  </td>
                </tr>
              } @empty {
                <tr><td colspan="5" class="empty">Henüz demo veya iletişim talebi yok.</td></tr>
              }
            </tbody>
          </table>
        </div>
      }

      <!-- TAB 5: PUSH & FIREBASE (FCM v1) -->
      @if (tab() === 'sms') {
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
            <p class="text-xs muted">Açarken hesap ve gönderici adı Netgsm'den doğrulanır (kredi harcamaz). Sitelerin aylık SMS hakkı "Siteler &amp; Paketler" sekmesinden verilir.</p>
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
      }

      @if (tab() === 'push') {
        <div class="grid grid-cols-1 lg:grid-cols-2 gap-6">
          <form class="ui-card p-5 space-y-4" (ngSubmit)="savePushConfig()">
            <div class="flex items-center justify-between gap-2">
              <div>
                <h2 class="ui-card-title">Firebase Cloud Messaging (FCM v1) Ayarları</h2>
                <p class="text-xs muted mt-0.5">
                  Ücretsiz Firebase projenizden aldığınız Service Account JSON'ı yapıştırın. Private key veritabanında şifrelenerek saklanır ve bir daha düz metin olarak gösterilmez.
                </p>
              </div>
              <span class="ui-status" [class]="pushConfig()?.isEnabled ? 'ui-status--success' : 'ui-status--warning'">
                {{ pushConfig()?.isEnabled ? 'Aktif' : 'Pasif' }}
              </span>
            </div>

            @if (pushConfig(); as cfg) {
              <div class="p-3 rounded-lg border text-xs space-y-1" style="border-color: var(--ui-border);">
                <div><strong>Proje ID:</strong> {{ cfg.projectId || 'Henüz tanımlı değil' }}</div>
                <div><strong>Service Account:</strong> {{ cfg.clientEmail || '—' }}</div>
                <div><strong>Private Key:</strong> {{ cfg.hasPrivateKey ? 'Şifreli olarak kayıtlı ✓' : 'Eksik' }} · <strong>Kayıtlı Mobil Cihaz:</strong> {{ cfg.activeDeviceCount }}</div>
              </div>
            }

            <label class="flex items-center gap-2 text-sm font-bold cursor-pointer">
              <input type="checkbox" name="pushEnabled" [(ngModel)]="pushEnabled" />
              Mobil Push Bildirimlerini Etkinleştir (Android &amp; iOS)
            </label>

            <label class="block space-y-1">
              <span class="text-xs font-bold muted">Firebase Service Account JSON (Tek Seferde Yapıştırın)</span>
              <textarea name="pushServiceJson" [(ngModel)]="pushServiceJson" rows="6"
                placeholder='{"type":"service_account","project_id":"...","client_email":"...","private_key":"-----BEGIN PRIVATE KEY-----..."}'
                class="w-full p-2.5 rounded-lg border font-mono text-xs"></textarea>
            </label>

            <div class="grid grid-cols-1 sm:grid-cols-2 gap-3">
              <label class="block space-y-1">
                <span class="text-xs font-bold muted">Veya Project ID</span>
                <input name="pushProjectId" [(ngModel)]="pushProjectId" placeholder="site-yonetimi-prod" class="w-full p-2 rounded-lg border text-sm" />
              </label>
              <label class="block space-y-1">
                <span class="text-xs font-bold muted">Client Email</span>
                <input name="pushClientEmail" [(ngModel)]="pushClientEmail" placeholder="firebase-adminsdk@..." class="w-full p-2 rounded-lg border text-sm" />
              </label>
            </div>

            <button type="submit" class="primary" [disabled]="loading()">Firebase Yapılandırmasını Şifrele &amp; Kaydet</button>
          </form>

          <form class="ui-card p-5 space-y-4" (ngSubmit)="sendTestPush()">
            <div>
              <h2 class="ui-card-title">Test Push Bildirimi Gönder</h2>
              <p class="text-xs muted mt-0.5">
                Kaydettiğiniz Firebase FCM bağlantısını doğrulamak için bir cihaz token'ına (veya kendi mobil cihazınıza) test bildirimi gönderin.
              </p>
            </div>
            <label class="block space-y-1">
              <span class="text-xs font-bold muted">Hedef FCM Cihaz Token'ı (Boş bırakılırsa kendi cihazınız)</span>
              <input name="testPushToken" [(ngModel)]="testPushToken" placeholder="fcm-device-token..." class="w-full p-2 rounded-lg border font-mono text-xs" />
            </label>
            <label class="block space-y-1">
              <span class="text-xs font-bold muted">Başlık</span>
              <input name="testPushTitle" [(ngModel)]="testPushTitle" class="w-full p-2 rounded-lg border text-sm" />
            </label>
            <label class="block space-y-1">
              <span class="text-xs font-bold muted">Mesaj</span>
              <input name="testPushBody" [(ngModel)]="testPushBody" class="w-full p-2 rounded-lg border text-sm" />
            </label>
            <button type="submit" class="secondary" [disabled]="loading()">Test Bildirimi Gönder</button>
          </form>
        </div>
      }
    </section>
  `
})
export class SiteManagementAdminComponent implements OnInit {
  private readonly service = inject(SiteManagementAdminService);

  readonly tab = signal<AdminTab>('overview');
  readonly loading = signal(false);
  readonly error = signal<string | null>(null);
  readonly feedback = signal<string | null>(null);

  readonly overview = signal<SiteManagementAdminOverview | null>(null);
  readonly properties = signal<AdminPropertyItem[]>([]);
  readonly cmsSections = signal<AdminCmsSection[]>([]);
  readonly inquiries = signal<ContactInquiryItem[]>([]);
  readonly pushConfig = signal<PushProviderConfig | null>(null);
  readonly smsSettings = signal<TextMessagingSettings | null>(null);
  readonly smsStats = signal<TextMessagingStats | null>(null);
  readonly smsBusy = signal(false);
  smsEnabled = false;
  smsUserCode = '';
  smsSender = '';
  smsPassword = '';
  smsTestPhone = '';
  editSmsLimit = 0;

  pushEnabled = false;
  pushServiceJson = '';
  pushProjectId = '';
  pushClientEmail = '';
  testPushToken = '';
  testPushTitle = 'Site Yönetimi Test Bildirimi';
  testPushBody = 'Firebase FCM push bağlantınız başarıyla çalışıyor!';

  readonly editingProperty = signal<AdminPropertyItem | null>(null);
  editPlanName = '';
  editPlanEnds = '';
  editTrialEnds = '';
  readonly companyFields = COMPANY_FIELDS;
  readonly company = signal<SiteCompanyProfile | null>(null);
  editUnitLimit = 25;
  editLateFee = 5;
  editStatus = 1;

  cmsKey = 'hero';
  cmsTitle = '';
  cmsSubtitle = '';
  cmsPayload = '{}';
  cmsOrder = 1;
  cmsPublished = true;

  ngOnInit(): void {
    this.loadOverview();
  }

  switchTab(next: AdminTab): void {
    this.tab.set(next);
    this.feedback.set(null);
    this.error.set(null);
    this.refreshCurrent();
  }

  refreshCurrent(): void {
    switch (this.tab()) {
      case 'overview': this.loadOverview(); break;
      case 'properties': this.loadProperties(); break;
      case 'company': this.loadCompany(); break;
      case 'cms': this.loadCms(); break;
      case 'inquiries': this.loadInquiries(); break;
      case 'push': this.loadPushConfig(); break;
      case 'sms': this.loadSms(); break;
    }
  }

  propertyTypeLabel(type: number): string {
    switch (type) {
      case 1: return 'Apartman';
      case 2: return 'Site';
      case 3: return 'Rezidans';
      case 4: return 'İş Merkezi';
      default: return 'Diğer';
    }
  }

  selectProperty(item: AdminPropertyItem): void {
    this.editingProperty.set(item);
    this.editPlanName = item.planName ?? '';
    this.editUnitLimit = item.unitCapacityLimit;
    this.editLateFee = item.monthlyLateFeePercent;
    this.editStatus = item.status;
    this.editPlanEnds = item.planEndsAtUtc?.slice(0, 10) ?? '';
    this.editTrialEnds = item.trialEndsAtUtc?.slice(0, 10) ?? '';
    this.editSmsLimit = item.smsMonthlyLimit ?? 0;
  }

  loadSms(): void {
    this.service.getTextMessaging().subscribe({
      next: s => { this.smsSettings.set(s); this.smsEnabled = s.enabled; this.smsUserCode = s.userCode; this.smsSender = s.senderName; this.smsPassword = ''; },
      error: () => this.error.set('SMS ayarları alınamadı.')
    });
    this.service.getTextMessagingStats().subscribe({ next: s => this.smsStats.set(s), error: () => this.smsStats.set(null) });
  }

  saveSms(): void {
    this.smsBusy.set(true);
    this.error.set(null);
    this.service.saveTextMessaging({ enabled: this.smsEnabled, userCode: this.smsUserCode.trim(), senderName: this.smsSender.trim(), password: this.smsPassword.trim() || null })
      .subscribe({
        next: s => { this.smsBusy.set(false); this.smsSettings.set(s); this.smsEnabled = s.enabled; this.smsPassword = ''; this.feedback.set(s.enabled ? 'Netgsm hesabı doğrulandı, SMS açık.' : 'SMS ayarları kaydedildi (kapalı).'); },
        error: err => { this.smsBusy.set(false); this.error.set(err?.error?.message ?? 'SMS ayarları kaydedilemedi.'); }
      });
  }

  sendSmsTest(): void {
    this.smsBusy.set(true);
    this.error.set(null);
    this.service.sendTestText(this.smsTestPhone.trim()).subscribe({
      next: r => { this.smsBusy.set(false); this.feedback.set(`Deneme SMS'i gönderildi (Netgsm iş no: ${r.providerMessageId ?? '—'}).`); this.loadSms(); },
      error: err => { this.smsBusy.set(false); this.error.set(err?.error?.message ?? 'Deneme SMS\'i gönderilemedi.'); }
    });
  }

  planText(item: AdminPropertyItem): string {
    const now = Date.now();
    const d = (v: string) => new Date(v).toLocaleDateString('tr-TR');
    if (item.planEndsAtUtc && new Date(item.planEndsAtUtc).getTime() > now) return `Plan ${d(item.planEndsAtUtc)} tarihine kadar`;
    if (item.trialEndsAtUtc && new Date(item.trialEndsAtUtc).getTime() > now) return `Deneme ${d(item.trialEndsAtUtc)} tarihine kadar`;
    if (item.planEndsAtUtc || item.trialEndsAtUtc) return 'Süresi doldu (abonelik servisi yoksa salt okunur)';
    return 'Süresiz';
  }

  loadCompany(): void {
    this.service.getCompany().subscribe({ next: c => this.company.set(c), error: () => this.error.set('Şirket bilgileri alınamadı.') });
  }

  saveCompany(): void {
    const c = this.company();
    if (!c) return;
    this.service.saveCompany(c).subscribe({
      next: saved => { this.company.set(saved); this.feedback.set('Şirket bilgileri kaydedildi.'); },
      error: err => this.error.set(err?.error?.message ?? 'Şirket bilgileri kaydedilemedi.')
    });
  }

  savePropertyPlan(): void {
    const prop = this.editingProperty();
    if (!prop) return;
    this.service.updatePropertyPlan(prop.id, {
      planName: this.editPlanName,
      unitCapacityLimit: this.editUnitLimit,
      status: this.editStatus,
      monthlyLateFeePercent: this.editLateFee,
      planEndsAtUtc: this.editPlanEnds ? new Date(this.editPlanEnds + 'T23:59:59+03:00').toISOString() : null,
      trialEndsAtUtc: this.editTrialEnds ? new Date(this.editTrialEnds + 'T23:59:59+03:00').toISOString() : null,
      smsMonthlyLimit: Math.max(0, Math.round(this.editSmsLimit || 0))
    }).subscribe({
      next: () => {
        this.editingProperty.set(null);
        this.feedback.set(`${prop.name} plan ve limit ayarları güncellendi.`);
        this.loadProperties();
      },
      error: () => this.error.set('Plan ayarları güncellenemedi.')
    });
  }

  editCms(sec: AdminCmsSection): void {
    this.cmsKey = sec.sectionKey;
    this.cmsTitle = sec.title;
    this.cmsSubtitle = sec.subtitle ?? '';
    this.cmsPayload = sec.payloadJson;
    this.cmsOrder = sec.displayOrder;
    this.cmsPublished = sec.isPublished;
  }

  saveCms(): void {
    this.service.upsertCmsSection({
      sectionKey: this.cmsKey,
      title: this.cmsTitle,
      subtitle: this.cmsSubtitle,
      payloadJson: this.cmsPayload,
      isPublished: this.cmsPublished,
      displayOrder: this.cmsOrder
    }).subscribe({
      next: () => {
        this.feedback.set(`CMS bölümü (${this.cmsKey}) kaydedildi.`);
        this.loadCms();
      },
      error: () => this.error.set('CMS bölümü kaydedilemedi.')
    });
  }

  markReviewed(id: string): void {
    this.service.markInquiryReviewed(id).subscribe({
      next: () => {
        this.feedback.set('Talep incelendi olarak işaretlendi.');
        this.loadInquiries();
      },
      error: () => this.error.set('Talep güncellenemedi.')
    });
  }

  private loadOverview(): void {
    this.loading.set(true);
    this.error.set(null);
    this.service.getOverview().pipe(finalize(() => this.loading.set(false))).subscribe({
      next: data => this.overview.set(data),
      error: () => this.error.set('Site yönetimi servisi yanıt vermedi.')
    });
  }

  private loadProperties(): void {
    this.loading.set(true);
    this.error.set(null);
    this.service.getProperties().pipe(finalize(() => this.loading.set(false))).subscribe({
      next: list => this.properties.set(list),
      error: () => this.error.set('Site listesi yüklenemedi.')
    });
  }

  private loadCms(): void {
    this.loading.set(true);
    this.error.set(null);
    this.service.getCmsSections().pipe(finalize(() => this.loading.set(false))).subscribe({
      next: list => this.cmsSections.set(list),
      error: () => this.error.set('CMS bölümleri yüklenemedi.')
    });
  }

  private loadInquiries(): void {
    this.loading.set(true);
    this.error.set(null);
    this.service.getInquiries().pipe(finalize(() => this.loading.set(false))).subscribe({
      next: list => this.inquiries.set(list),
      error: () => this.error.set('Demo talepleri yüklenemedi.')
    });
  }

  private loadPushConfig(): void {
    this.loading.set(true);
    this.error.set(null);
    this.service.getPushConfig().pipe(finalize(() => this.loading.set(false))).subscribe({
      next: cfg => {
        this.pushConfig.set(cfg);
        this.pushEnabled = cfg.isEnabled;
        this.pushProjectId = cfg.projectId ?? '';
        this.pushClientEmail = cfg.clientEmail ?? '';
      },
      error: () => this.error.set('Push yapılandırması yüklenemedi.')
    });
  }

  savePushConfig(): void {
    this.loading.set(true);
    this.error.set(null);
    this.service.upsertPushConfig({
      isEnabled: this.pushEnabled,
      serviceAccountJson: this.pushServiceJson.trim() || null,
      projectId: this.pushProjectId.trim() || null,
      clientEmail: this.pushClientEmail.trim() || null
    }).pipe(finalize(() => this.loading.set(false))).subscribe({
      next: cfg => {
        this.pushConfig.set(cfg);
        this.pushServiceJson = ''; // Güvenlik: textarea temizlenir
        this.feedback.set('Firebase FCM yapılandırması şifrelenerek kaydedildi ve AuditLog\'a işlendi.');
      },
      error: err => this.error.set(err?.error?.message || 'Firebase yapılandırması kaydedilemedi.')
    });
  }

  sendTestPush(): void {
    this.loading.set(true);
    this.error.set(null);
    this.service.sendTestPush({
      targetToken: this.testPushToken.trim() || null,
      title: this.testPushTitle,
      body: this.testPushBody
    }).pipe(finalize(() => this.loading.set(false))).subscribe({
      next: res => this.feedback.set(`Test sonucu: ${res.statusMessage}`),
      error: err => this.error.set(err?.error?.statusMessage || err?.error?.message || 'Test push gönderilemedi.')
    });
  }
}
