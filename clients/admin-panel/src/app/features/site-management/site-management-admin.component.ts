import { CommonModule } from '@angular/common';
import { Component, OnInit, computed, inject, signal, ChangeDetectionStrategy } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { finalize } from 'rxjs';
import { ToasterService } from '../../core/services/toaster.service';
import { SiteContentEditorComponent } from './site-content-editor.component';
import { SiteLegacyImportComponent } from './legacy-import.component';
import { SiteFilesComponent } from './site-files.component';
import {
  AdminPropertyItem,
  ContactInquiryItem,
  SiteCompanyProfile,
  SiteManagementAdminOverview,
  SiteManagementAdminService
} from './site-management-admin.service';

type AdminTab = 'overview' | 'properties' | 'company' | 'content' | 'inquiries' | 'legacy' | 'files';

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
  imports: [CommonModule, FormsModule, SiteContentEditorComponent, SiteLegacyImportComponent, SiteFilesComponent],
  changeDetection: ChangeDetectionStrategy.Eager,
  template: `
    <section class="ui-page space-y-6" aria-labelledby="site-admin-title">
      <header class="ui-page-header">
        <div>
          <p class="text-xs font-bold uppercase tracking-wider" style="color: var(--ui-brand);">ÜRÜN OPERASYONLARI · ONAL SİTE TAKİP</p>
          <h1 id="site-admin-title" class="ui-page-title">OnAl Site Takip</h1>
          <p class="ui-page-description">
            OnAl Site Takip yönetimi: tüm siteler, abonelik ve daire sınırları, şirket bilgileri, onalsitetakip.com'un bütün metinleri, iletişim mesajları. Push ve SMS ayarları Destek ve bildirim menüsünde (tüm ürünler için ortak).
          </p>
        </div>
        <button type="button" class="primary" (click)="refreshCurrent()" [disabled]="loading()">Yenile</button>
      </header>

      <!-- Tabs -->
      <nav class="flex flex-wrap gap-2 border-b pb-3" style="border-color: var(--ui-border);">
        <button type="button" [class]="tab() === 'overview' ? 'primary' : 'secondary'" (click)="switchTab('overview')">Genel Bakış</button>
        <button type="button" [class]="tab() === 'properties' ? 'primary' : 'secondary'" (click)="switchTab('properties')">Siteler &amp; Paketler</button>
        <button type="button" [class]="tab() === 'company' ? 'primary' : 'secondary'" (click)="switchTab('company')">Şirket bilgileri</button>
        <button type="button" [class]="tab() === 'content' ? 'primary' : 'secondary'" (click)="switchTab('content')">Site içeriği</button>
        <button type="button" [class]="tab() === 'inquiries' ? 'primary' : 'secondary'" (click)="switchTab('inquiries')">İletişim mesajları @if (pendingCount()) { <span class="ui-status ui-status--warning">{{ pendingCount() }}</span> }</button>
        <button type="button" [class]="tab() === 'legacy' ? 'primary' : 'secondary'" (click)="switchTab('legacy')">Eski programdan aktar</button>
        <button type="button" [class]="tab() === 'files' ? 'primary' : 'secondary'" (click)="switchTab('files')">Dosyalar</button>
      </nav>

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
            <h2 class="text-sm font-bold muted">Düzenlenen içerik · Yanıt bekleyen mesaj</h2>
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
                      {{ statusLabel(item.status) }}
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
                <input name="lateFee" type="number" step="0.5" min="0" max="10" [(ngModel)]="editLateFee" class="w-full p-2 rounded-lg border" />
              </label>
              <label class="block space-y-1">
                <span class="text-xs font-bold muted">Durum</span>
                <select name="status" [(ngModel)]="editStatus" class="w-full p-2 rounded-lg border">
                  <option [ngValue]="1">Aktif</option>
                  <option [ngValue]="2">Askıya Alınmış</option>
                  <option [ngValue]="3">Arşivlenmiş</option>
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
              <button type="submit" class="primary" [disabled]="savingPlan()">{{ savingPlan() ? 'Kaydediliyor…' : 'Kaydet' }}</button>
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
            <div class="ui-actions"><button type="submit" class="primary" [disabled]="savingCompany()">{{ savingCompany() ? 'Kaydediliyor…' : 'Kaydet' }}</button></div>
          </form>
        }
      }

      <!-- TAB 3: SITE CONTENT (every text of onalsitetakip.com, 28.11.2026) -->
      @if (tab() === 'content') { <app-site-content-editor /> }

      <!-- TAB 5: ONE-TIME MOVE FROM THE OLD DESKTOP PROGRAM (14.12.2026) -->
      @if (tab() === 'legacy') { <app-site-legacy-import [properties]="properties()" /> }
      @if (tab() === 'files') { <app-site-files [properties]="properties()" /> }

      <!-- TAB 4: CONTACT MESSAGES (answered from here by e-mail, 28.11.2026) -->
      @if (tab() === 'inquiries') {
        <div class="flex flex-wrap items-center gap-2">
          <button type="button" [class]="inquiryFilter() === 'pending' ? 'primary' : 'secondary'" (click)="inquiryFilter.set('pending')">Yanıt bekleyen ({{ pendingCount() }})</button>
          <button type="button" [class]="inquiryFilter() === 'all' ? 'primary' : 'secondary'" (click)="inquiryFilter.set('all')">Tümü ({{ inquiries().length }})</button>
          <span class="text-xs muted">Yanıtınız e-postayla gider; kişi yanıtlarsa şirket e-posta adresinize gelir.</span>
        </div>
        <div class="space-y-3">
          @for (inq of visibleInquiries(); track inq.id) {
            <article class="ui-card p-4 space-y-3">
              <div class="flex flex-wrap items-start justify-between gap-3">
                <div>
                  <h3 class="font-bold">{{ inq.fullName }}
                    <span class="ui-status" [class]="inq.isReviewed ? 'ui-status--success' : 'ui-status--warning'">{{ statusOf(inq) }}</span></h3>
                  <p class="text-xs muted">
                    <a [href]="'mailto:' + inq.email">{{ inq.email }}</a>{{ inq.phoneNumber ? ' · ' + inq.phoneNumber : '' }}
                    {{ inq.propertyName ? ' · ' + inq.propertyName : '' }}{{ inq.estimatedUnitCount ? ' (' + inq.estimatedUnitCount + ' daire)' : '' }}
                    · {{ inq.createdAtUtc | date: 'dd.MM.yyyy HH:mm' }}
                  </p>
                </div>
                <div class="flex gap-2">
                  @if (!inq.isReviewed) { <button type="button" class="secondary" (click)="markReviewed(inq.id)">Yanıtsız kapat</button> }
                  <button type="button" [class]="openInquiry() === inq.id ? 'primary' : 'secondary'" (click)="toggleInquiry(inq.id)">{{ openInquiry() === inq.id ? 'Kapat' : 'Yanıtla' }}</button>
                </div>
              </div>
              <p class="text-sm whitespace-pre-line">{{ inq.message }}</p>
              @for (r of inq.replies ?? []; track r.id) {
                <div class="p-3 rounded-xl text-sm space-y-1" style="background: var(--ui-surface-2, var(--ui-bg));">
                  <p class="text-xs muted">Yanıt · {{ r.sentAtUtc | date: 'dd.MM.yyyy HH:mm' }} · {{ r.subject }}</p>
                  <p class="whitespace-pre-line">{{ r.body }}</p>
                </div>
              }
              @if (openInquiry() === inq.id) {
                <form class="space-y-2" (ngSubmit)="sendReply(inq)">
                  <label class="block space-y-1"><span class="text-xs font-bold muted">Konu (boş: “OnAl Site Takip: mesajınıza yanıt”)</span>
                    <input name="replySubject" maxlength="200" [(ngModel)]="replySubject" class="w-full p-2 rounded-lg border" /></label>
                  <label class="block space-y-1"><span class="text-xs font-bold muted">Yanıtınız ({{ replyBody.length }}/5000)</span>
                    <textarea name="replyBody" rows="6" maxlength="5000" [(ngModel)]="replyBody" class="w-full p-2 rounded-lg border" placeholder="E-posta “Merhaba {{ inq.fullName }},” ile başlar; onların mesajı altta alıntılanır."></textarea></label>
                  <div class="ui-actions">
                    <button type="submit" class="primary" [disabled]="sendingReply() || replyBody.trim().length < 2">{{ sendingReply() ? 'Gönderiliyor…' : 'Yanıtı gönder' }}</button>
                  </div>
                </form>
              }
            </article>
          } @empty {
            <div class="ui-card p-5"><p class="muted">{{ inquiryFilter() === 'pending' ? 'Yanıt bekleyen mesaj yok.' : 'Henüz iletişim mesajı yok.' }}</p></div>
          }
        </div>
      }
    </section>
  `
})
export class SiteManagementAdminComponent implements OnInit {
  private readonly service = inject(SiteManagementAdminService);
  // Save results are toasts (28.11.2026): a card at the top of the page was out of sight below a long form.
  private readonly toaster = inject(ToasterService);

  readonly tab = signal<AdminTab>('overview');
  readonly loading = signal(false);
  readonly error = signal<string | null>(null);
  readonly savingCompany = signal(false);
  readonly savingPlan = signal(false);

  readonly overview = signal<SiteManagementAdminOverview | null>(null);
  readonly properties = signal<AdminPropertyItem[]>([]);
  readonly inquiries = signal<ContactInquiryItem[]>([]);
  editSmsLimit = 0;


  readonly editingProperty = signal<AdminPropertyItem | null>(null);
  editPlanName = '';
  editPlanEnds = '';
  editTrialEnds = '';
  readonly companyFields = COMPANY_FIELDS;
  readonly company = signal<SiteCompanyProfile | null>(null);
  editUnitLimit = 25;
  editLateFee = 5;
  editStatus = 1;

  readonly inquiryFilter = signal<'pending' | 'all'>('pending');
  readonly openInquiry = signal<string | null>(null);
  readonly sendingReply = signal(false);
  replySubject = '';
  replyBody = '';

  ngOnInit(): void {
    this.loadOverview();
    // The tab shows how many messages wait for an answer.
    this.service.getInquiries().subscribe({ next: list => this.inquiries.set(list), error: () => {} });
  }

  switchTab(next: AdminTab): void {
    this.tab.set(next);
    this.error.set(null);
    this.refreshCurrent();
  }

  refreshCurrent(): void {
    switch (this.tab()) {
      case 'overview': this.loadOverview(); break;
      case 'properties': this.loadProperties(); break;
      case 'legacy': this.loadProperties(); break;
      case 'files': this.loadProperties(); break;
      case 'company': this.loadCompany(); break;
      case 'content': break;
      case 'inquiries': this.loadInquiries(); break;
    }
  }

  statusLabel(status: number): string {
    return status === 1 ? 'Aktif' : status === 3 ? 'Arşivlenmiş' : 'Askıda';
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

  planText(item: AdminPropertyItem): string {
    const now = Date.now();
    const d = (v: string) => new Date(v).toLocaleDateString('tr-TR');
    if (item.planEndsAtUtc && new Date(item.planEndsAtUtc).getTime() > now) return `Plan ${d(item.planEndsAtUtc)} tarihine kadar`;
    if (item.trialEndsAtUtc && new Date(item.trialEndsAtUtc).getTime() > now) return `Deneme ${d(item.trialEndsAtUtc)} tarihine kadar`;
    if (item.planEndsAtUtc || item.trialEndsAtUtc) return 'Süresi doldu (abonelik servisi yoksa salt okunur)';
    return 'Süresiz';
  }

  loadCompany(): void {
    this.loading.set(true);
    this.service.getCompany().pipe(finalize(() => this.loading.set(false))).subscribe({ next: c => this.company.set(c), error: () => this.error.set('Şirket bilgileri alınamadı.') });
  }

  saveCompany(): void {
    const c = this.company();
    if (!c) return;
    if (this.savingCompany()) return;
    this.savingCompany.set(true);
    this.service.saveCompany(c).pipe(finalize(() => this.savingCompany.set(false))).subscribe({
      next: saved => { this.company.set(saved); this.toaster.success('Şirket bilgileri kaydedildi.'); },
      error: err => this.toaster.error(serverMessage(err, 'Şirket bilgileri kaydedilemedi.'))
    });
  }

  savePropertyPlan(): void {
    const prop = this.editingProperty();
    if (!prop || this.savingPlan()) return;
    const problem = planProblem(this.editUnitLimit, this.editLateFee, this.editSmsLimit);
    if (problem) { this.toaster.error(problem); return; }
    this.savingPlan.set(true);
    this.service.updatePropertyPlan(prop.id, {
      planName: this.editPlanName,
      unitCapacityLimit: this.editUnitLimit,
      status: this.editStatus,
      monthlyLateFeePercent: this.editLateFee,
      planEndsAtUtc: this.editPlanEnds ? new Date(this.editPlanEnds + 'T23:59:59+03:00').toISOString() : null,
      trialEndsAtUtc: this.editTrialEnds ? new Date(this.editTrialEnds + 'T23:59:59+03:00').toISOString() : null,
      smsMonthlyLimit: Math.max(0, Math.round(this.editSmsLimit || 0))
    }).pipe(finalize(() => this.savingPlan.set(false))).subscribe({
      next: () => {
        this.editingProperty.set(null);
        this.toaster.success(`${prop.name} plan ve limit ayarları güncellendi.`);
        this.loadProperties();
      },
      error: err => this.toaster.error(serverMessage(err, 'Plan ayarları güncellenemedi.'))
    });
  }

  readonly pendingCount = computed(() => this.inquiries().filter(i => !i.isReviewed).length);
  readonly visibleInquiries = computed(() => this.inquiryFilter() === 'pending' ? this.inquiries().filter(i => !i.isReviewed) : this.inquiries());

  statusOf(inq: ContactInquiryItem): string {
    if (inq.replies?.length) return `Yanıtlandı (${inq.replies.length})`;
    return inq.isReviewed ? 'Kapatıldı' : 'Yanıt bekliyor';
  }

  toggleInquiry(id: string): void {
    this.openInquiry.set(this.openInquiry() === id ? null : id);
    this.replySubject = '';
    this.replyBody = '';
  }

  sendReply(inq: ContactInquiryItem): void {
    const body = this.replyBody.trim();
    if (this.sendingReply() || body.length < 2) return;
    this.sendingReply.set(true);
    this.service.replyToInquiry(inq.id, { subject: this.replySubject.trim() || null, body }).pipe(finalize(() => this.sendingReply.set(false))).subscribe({
      next: reply => {
        this.inquiries.update(list => list.map(x => x.id === inq.id ? { ...x, isReviewed: true, replies: [...(x.replies ?? []), reply] } : x));
        this.openInquiry.set(null);
        this.replyBody = '';
        this.replySubject = '';
        this.toaster.success(`Yanıt ${inq.email} adresine gönderildi.`);
      },
      error: err => this.toaster.error(serverMessage(err, 'Yanıt gönderilemedi.'))
    });
  }

  markReviewed(id: string): void {
    this.service.markInquiryReviewed(id).subscribe({
      next: () => {
        this.toaster.success('Mesaj yanıtsız kapatıldı.');
        this.loadInquiries();
      },
      error: err => this.toaster.error(serverMessage(err, 'Talep güncellenemedi.'))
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

  private loadInquiries(): void {
    this.loading.set(true);
    this.error.set(null);
    this.service.getInquiries().pipe(finalize(() => this.loading.set(false))).subscribe({
      next: list => this.inquiries.set(list),
      error: () => this.error.set('İletişim mesajları yüklenemedi.')
    });
  }

}

/** The service's own message (`{ code, message }`) when it sent one; otherwise the fallback. */
function serverMessage(err: unknown, fallback: string): string {
  const body = (err as { error?: { message?: unknown; title?: unknown } } | null)?.error;
  const text = typeof body?.message === 'string' ? body.message : null;
  return text && text.trim() ? text : fallback;
}

/** An empty number box binds null; catch it here instead of a bare 400 from the service. */
function planProblem(unitLimit: unknown, lateFee: unknown, smsLimit: unknown): string | null {
  const n = (v: unknown) => (v === null || v === undefined || v === '' ? NaN : Number(v));
  if (!(n(unitLimit) >= 1)) return 'Daire kapasite limiti en az 1 olmalıdır.';
  const fee = n(lateFee);
  if (!(fee >= 0 && fee <= 10)) return 'Aylık gecikme oranı %0 ile %10 arasında olmalıdır.';
  const sms = smsLimit === null || smsLimit === undefined || smsLimit === '' ? 0 : Number(smsLimit);
  if (!(sms >= 0 && sms <= 100_000)) return 'Aylık SMS hakkı 0 ile 100.000 arasında olmalıdır.';
  return null;
}
