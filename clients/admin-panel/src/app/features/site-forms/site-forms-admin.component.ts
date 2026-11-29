import { HttpErrorResponse } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, OnInit, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { firstValueFrom } from 'rxjs';
import {
  CampaignStatus, ContactDetailsAdmin, ContactDetailsKey, ContactDetailsRequest, ContactDetailsRow, ContactField, FormCampaign, FormMessage,
  FormSubscriber, FormSubscriberStatus, SiteFormsAdminService
} from '../../core/services/site-forms-admin.service';
import { ToasterService } from '../../core/services/toaster.service';
import { FORM_SITE_NAMES, FormSite } from '../../shared/site-forms/site-forms';

type Tab = 'messages' | 'subscribers' | 'campaigns' | 'details';
type HideFlag = 'hideEmail' | 'hidePhone' | 'hideAddress' | 'hideWorkingHours' | 'hideMapUrl';
export type DetailSource = 'own' | 'shared' | 'hidden' | 'empty';

/** The contact details' fields, in the order the pages show them. */
const CONTACT_FIELDS: readonly { key: ContactField; hide: HideFlag; label: string; hint: string; multiline: boolean; type: string; max: number }[] = [
  { key: 'email', hide: 'hideEmail', label: 'E-posta', hint: 'Ziyaretçinin yazabileceği adres, örneğin bilgi@eduivme.com.', multiline: false, type: 'email', max: 254 },
  { key: 'phone', hide: 'hidePhone', label: 'Telefon', hint: 'Örnek: +90 212 000 00 00. Telefonda numaraya dokunulunca arama başlar.', multiline: false, type: 'tel', max: 40 },
  { key: 'address', hide: 'hideAddress', label: 'Adres', hint: 'Her satır sayfada ayrı satırda görünür.', multiline: true, type: 'text', max: 300 },
  { key: 'workingHours', hide: 'hideWorkingHours', label: 'Çalışma saatleri', hint: 'Örnek: Hafta içi 09.00–18.00', multiline: true, type: 'text', max: 200 },
  { key: 'mapUrl', hide: 'hideMapUrl', label: 'Harita bağlantısı', hint: 'Google Haritalar\'da yerinizi açın, Paylaş › Bağlantıyı kopyala deyip buraya yapıştırın. Sayfada "Haritada aç" bağlantısı olur.', multiline: false, type: 'url', max: 500 }
];

function emptyDetails(): ContactDetailsRequest {
  return { email: null, phone: null, address: null, workingHours: null, mapUrl: null,
    hideEmail: false, hidePhone: false, hideAddress: false, hideWorkingHours: false, hideMapUrl: false };
}
const SITES: FormSite[] = ['eduivme', 'maxkoc', 'maxkampus', 'masterhizliokuma'];
const SITE_KEY = 'site-forms-admin-site';
const SITE_ADDRESSES: Readonly<Record<FormSite, string>> = {
  eduivme: 'eduivme.com', maxkoc: 'maxkoc.com', maxkampus: 'maxkampus.com', masterhizliokuma: 'masterhizliokuma.com'
};

/**
 * İletişim ve bülten (28.11.2026): the four sites' contact messages (answered by e-mail from here), newsletter addresses
 * and newsletters, in one screen with a site picker. Messages and addresses are personal data given for one purpose:
 * answered messages go after 180 days, others after a year; an address that left is never written to again.
 */
@Component({
  selector: 'app-site-forms-admin',
  standalone: true,
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [FormsModule, RouterLink],
  styleUrls: ['../eduivme-site/eduivme-site-admin.component.scss', './site-forms-admin.component.scss'],
  templateUrl: './site-forms-admin.component.html'
})
export class SiteFormsAdminComponent implements OnInit {
  private readonly api = inject(SiteFormsAdminService);
  private readonly toaster = inject(ToasterService);
  private readonly route = inject(ActivatedRoute);
  readonly sites = SITES;
  readonly names = FORM_SITE_NAMES;
  readonly addresses = SITE_ADDRESSES;
  readonly tab = signal<Tab>('messages');
  readonly site = signal<FormSite>('eduivme');

  readonly messages = signal<FormMessage[]>([]);
  readonly subscribers = signal<FormSubscriber[]>([]);
  readonly campaigns = signal<FormCampaign[]>([]);
  readonly total = signal(0);
  readonly loading = signal(true);
  readonly loadError = signal('');
  readonly busy = signal(false);
  readonly confirming = signal<string | null>(null);
  readonly messageFilter = signal<'open' | 'answered' | null>('open');
  readonly subscriberFilter = signal<FormSubscriberStatus | null>('Confirmed');
  search = '';

  readonly replying = signal<string | null>(null);
  replyText = '';
  readonly editing = signal<FormCampaign | 'new' | null>(null);
  subject = '';
  body = '';
  readonly editorErrors = signal<Record<string, string>>({});
  readonly sendCheck = signal<{ id: string; count: number } | null>(null);

  readonly fields = CONTACT_FIELDS;
  readonly details = signal<ContactDetailsAdmin | null>(null);
  readonly detailsKey = signal<ContactDetailsKey>('shared');
  draft: ContactDetailsRequest = emptyDetails();
  readonly detailErrors = signal<Record<string, string>>({});

  ngOnInit(): void {
    this.route.paramMap.subscribe(params => {
      const tab = params.get('tab');
      this.tab.set(tab === 'subscribers' || tab === 'campaigns' || tab === 'details' ? tab : 'messages');
      const site = params.get('site') ?? this.route.snapshot.queryParamMap.get('site') ?? this.storedSite();
      this.site.set(SITES.includes(site as FormSite) ? site as FormSite : 'eduivme');
      if (this.tab() === 'details') this.detailsKey.set(SITES.includes(params.get('site') as FormSite) ? params.get('site') as FormSite : 'shared');
      this.reset();
      void this.load();
    });
  }

  chooseSite(site: FormSite): void {
    if (site === this.site()) return;
    this.site.set(site);
    try { localStorage.setItem(SITE_KEY, site); } catch { /* the choice is only for this visit */ }
    this.reset();
    void this.load();
  }

  title(): string {
    const tab = this.tab();
    return tab === 'messages' ? 'Mesajlar' : tab === 'subscribers' ? 'Aboneler' : tab === 'campaigns' ? 'Bültenler' : 'İletişim bilgileri';
  }

  async load(append = false): Promise<void> {
    if (!append) this.loading.set(true);
    this.loadError.set('');
    this.confirming.set(null);
    const site = this.site();
    try {
      if (this.tab() === 'messages') {
        const skip = append ? this.messages().length : 0;
        const page = await firstValueFrom(this.api.messages(site, this.messageFilter(), this.search, skip, 50));
        this.messages.set(append ? [...this.messages(), ...page.items] : page.items);
        this.total.set(page.total);
      } else if (this.tab() === 'subscribers') {
        const skip = append ? this.subscribers().length : 0;
        const page = await firstValueFrom(this.api.subscribers(site, this.subscriberFilter(), this.search, skip, 100));
        this.subscribers.set(append ? [...this.subscribers(), ...page.items] : page.items);
        this.total.set(page.total);
      } else if (this.tab() === 'campaigns') {
        this.campaigns.set(await firstValueFrom(this.api.campaigns(site)));
      } else {
        this.details.set(await firstValueFrom(this.api.contactDetails()));
        this.fillDraft();
      }
    } catch {
      this.loadError.set('Liste yüklenemedi. Bağlantınızı kontrol edip yeniden deneyin.');
    } finally {
      this.loading.set(false);
    }
  }

  more(): void { void this.load(true); }
  filterMessages(value: 'open' | 'answered' | null): void { this.messageFilter.set(value); void this.load(); }
  filterSubscribers(value: FormSubscriberStatus | null): void { this.subscriberFilter.set(value); void this.load(); }
  find(): void { void this.load(); }

  // ---- Messages ----

  openReply(item: FormMessage): void {
    this.replying.set(item.id);
    this.replyText = '';
  }

  async sendReply(item: FormMessage): Promise<void> {
    if (this.replyText.trim().length < 2) { this.toaster.warning('Yanıtınızı yazın.'); return; }
    this.busy.set(true);
    try {
      const saved = await firstValueFrom(this.api.reply(this.site(), item.id, this.replyText.trim()));
      this.messages.set(this.messages().map(message => message.id === saved.id ? saved : message));
      this.replying.set(null);
      this.toaster.success(`Yanıt ${item.email} adresine gönderildi.`);
    } catch (error) {
      this.toaster.error(problem(error, 'Yanıt gönderilemedi. Biraz sonra yeniden deneyin.'));
    } finally {
      this.busy.set(false);
    }
  }

  async answered(item: FormMessage, answered: boolean): Promise<void> {
    try {
      await firstValueFrom(this.api.markAnswered(this.site(), item.id, answered));
      this.toaster.success(answered ? 'Mesaj yanıtlandı olarak işaretlendi.' : 'Mesaj yanıt bekliyor olarak işaretlendi.');
      await this.load();
    } catch (error) {
      this.toaster.error(problem(error, 'Mesaj güncellenemedi.'));
    }
  }

  async removeMessage(item: FormMessage): Promise<void> {
    if (this.confirming() !== item.id) { this.confirming.set(item.id); return; }
    try {
      await firstValueFrom(this.api.deleteMessage(this.site(), item.id));
      this.toaster.success('Mesaj silindi.');
      await this.load();
    } catch (error) {
      this.toaster.error(problem(error, 'Mesaj silinemedi.'));
    }
  }

  // ---- Subscribers ----

  async removeSubscriber(item: FormSubscriber): Promise<void> {
    if (this.confirming() !== item.id) { this.confirming.set(item.id); return; }
    try {
      await firstValueFrom(this.api.deleteSubscriber(this.site(), item.id));
      this.toaster.success('Adres silindi.');
      await this.load();
    } catch (error) {
      this.toaster.error(problem(error, 'Adres silinemedi.'));
    }
  }

  async download(): Promise<void> {
    this.busy.set(true);
    try {
      const blob = await firstValueFrom(this.api.exportSubscribers(this.site()));
      const url = URL.createObjectURL(blob);
      const link = document.createElement('a');
      link.href = url;
      link.download = `${this.site()}-bulten-aboneleri.csv`;
      link.click();
      URL.revokeObjectURL(url);
    } catch (error) {
      this.toaster.error(problem(error, 'Liste indirilemedi.'));
    } finally {
      this.busy.set(false);
    }
  }

  statusLabel(status: FormSubscriberStatus): string {
    return status === 'Confirmed' ? 'Onaylı' : status === 'Pending' ? 'Onay bekliyor' : 'Ayrıldı';
  }

  // ---- Newsletters ----

  startNew(): void {
    this.editing.set('new');
    this.subject = '';
    this.body = '';
    this.editorErrors.set({});
  }

  edit(item: FormCampaign): void {
    this.editing.set(item);
    this.subject = item.subject;
    this.body = item.body;
    this.editorErrors.set({});
  }

  async save(): Promise<void> {
    const editing = this.editing();
    if (!editing) return;
    this.busy.set(true);
    this.editorErrors.set({});
    try {
      if (editing === 'new') await firstValueFrom(this.api.createCampaign(this.site(), this.subject, this.body));
      else await firstValueFrom(this.api.updateCampaign(this.site(), editing.id, this.subject, this.body));
      this.toaster.success('Bülten taslağı kaydedildi.');
      this.editing.set(null);
      await this.load();
    } catch (error) {
      this.editorErrors.set(fieldErrors(error));
      this.toaster.error(problem(error, 'Bülten kaydedilemedi.'));
    } finally {
      this.busy.set(false);
    }
  }

  async test(item: FormCampaign): Promise<void> {
    this.busy.set(true);
    try {
      await firstValueFrom(this.api.testCampaign(this.site(), item.id));
      this.toaster.success('Deneme e-postası kendi adresinize gönderildi.');
    } catch (error) {
      this.toaster.error(problem(error, 'Deneme e-postası gönderilemedi.'));
    } finally {
      this.busy.set(false);
    }
  }

  /** First press: how many confirmed readers it will reach. Second press: send. */
  async send(item: FormCampaign): Promise<void> {
    const check = this.sendCheck();
    if (check?.id !== item.id) {
      try {
        const page = await firstValueFrom(this.api.subscribers(this.site(), 'Confirmed', '', 0, 1));
        this.sendCheck.set({ id: item.id, count: page.total });
      } catch (error) {
        this.toaster.error(problem(error, 'Abone sayısı okunamadı.'));
      }
      return;
    }
    this.busy.set(true);
    try {
      await firstValueFrom(this.api.sendCampaign(this.site(), item.id));
      this.sendCheck.set(null);
      this.toaster.success('Gönderim başladı. E-postalar birkaç dakika içinde sırayla çıkar.');
      await this.load();
    } catch (error) {
      this.toaster.error(problem(error, 'Bülten gönderilemedi.'));
    } finally {
      this.busy.set(false);
    }
  }

  async removeCampaign(item: FormCampaign): Promise<void> {
    if (this.confirming() !== item.id) { this.confirming.set(item.id); return; }
    try {
      await firstValueFrom(this.api.deleteCampaign(this.site(), item.id));
      this.toaster.success('Taslak silindi.');
      await this.load();
    } catch (error) {
      this.toaster.error(problem(error, 'Taslak silinemedi.'));
    }
  }

  async delivery(item: FormCampaign): Promise<void> {
    try {
      const detail = await firstValueFrom(this.api.campaign(this.site(), item.id));
      this.campaigns.set(this.campaigns().map(campaign => campaign.id === detail.id ? detail : campaign));
      if (!detail.delivery) this.toaster.info('Teslim durumu şu an okunamadı.');
    } catch (error) {
      this.toaster.error(problem(error, 'Teslim durumu okunamadı.'));
    }
  }

  // ---- Contact details ----

  chooseDetails(key: ContactDetailsKey): void {
    if (key === this.detailsKey()) return;
    this.detailsKey.set(key);
    this.fillDraft();
  }

  detailsName(key: ContactDetailsKey): string { return key === 'shared' ? 'Tüm siteler' : this.names[key]; }

  /** The shared value a site's empty field falls back to. */
  sharedValue(field: ContactField): string | null { return this.details()?.shared[field] ?? null; }

  /** Where the value a site shows comes from: its own field, the shared one, hidden, or nothing at all. */
  source(site: FormSite, field: ContactField): DetailSource {
    const entry = this.details()?.sites.find(item => item.site === site);
    const flag = CONTACT_FIELDS.find(item => item.key === field)!.hide;
    if (entry?.own[flag]) return 'hidden';
    if (entry?.own[field]) return 'own';
    return this.sharedValue(field) ? 'shared' : 'empty';
  }

  shownValue(site: FormSite, field: ContactField): string | null {
    return this.details()?.sites.find(item => item.site === site)?.shown[field] ?? null;
  }

  sourceLabel(source: DetailSource): string {
    return source === 'own' ? 'Bu siteye özel' : source === 'shared' ? 'Ortak bilgi' : source === 'hidden' ? 'Bu sitede gösterilmiyor' : 'Boş, sayfada yok';
  }

  async saveDetails(): Promise<void> {
    const key = this.detailsKey();
    this.busy.set(true);
    this.detailErrors.set({});
    try {
      const request: ContactDetailsRequest = { ...this.draft };
      for (const field of CONTACT_FIELDS) request[field.key] = request[field.key]?.trim() || null;
      this.details.set(await firstValueFrom(this.api.saveContactDetails(key, request)));
      this.fillDraft();
      this.toaster.success(`${this.detailsName(key)} için iletişim bilgileri kaydedildi. Sitelerde bir dakika içinde görünür.`);
    } catch (error) {
      this.detailErrors.set(fieldErrors(error));
      this.toaster.error(problem(error, 'İletişim bilgileri kaydedilemedi.'));
    } finally {
      this.busy.set(false);
    }
  }

  private fillDraft(): void {
    const all = this.details();
    const key = this.detailsKey();
    const row: ContactDetailsRow | undefined = key === 'shared' ? all?.shared : all?.sites.find(item => item.site === key)?.own;
    this.draft = row ? {
      email: row.email, phone: row.phone, address: row.address, workingHours: row.workingHours, mapUrl: row.mapUrl,
      hideEmail: row.hideEmail, hidePhone: row.hidePhone, hideAddress: row.hideAddress, hideWorkingHours: row.hideWorkingHours, hideMapUrl: row.hideMapUrl
    } : emptyDetails();
    this.detailErrors.set({});
  }

  campaignLabel(status: CampaignStatus): string {
    return status === 'Draft' ? 'Taslak' : status === 'Sending' ? 'Gönderiliyor' : 'Gönderildi';
  }

  time(value: string | null): string {
    if (!value) return '';
    const date = new Date(/[zZ]|[+-]\d\d:?\d\d$/.test(value) ? value : value + 'Z');
    if (Number.isNaN(date.getTime())) return value;
    return new Intl.DateTimeFormat('tr-TR', { day: 'numeric', month: 'long', year: 'numeric', hour: '2-digit', minute: '2-digit', timeZone: 'Europe/Istanbul' })
      .format(date).replace(',', '');
  }

  private reset(): void {
    this.messages.set([]);
    this.subscribers.set([]);
    this.campaigns.set([]);
    this.total.set(0);
    this.replying.set(null);
    this.editing.set(null);
    this.sendCheck.set(null);
    this.search = '';
  }

  private storedSite(): string | null {
    try { return localStorage.getItem(SITE_KEY); } catch { return null; }
  }
}

function problem(error: unknown, fallback: string): string {
  if (error instanceof HttpErrorResponse && typeof error.error?.detail === 'string' && error.error.detail) return error.error.detail;
  return fallback;
}

function fieldErrors(error: unknown): Record<string, string> {
  const errors = error instanceof HttpErrorResponse ? (error.error as { errors?: Record<string, unknown> } | null)?.errors : null;
  const result: Record<string, string> = {};
  for (const [key, value] of Object.entries(errors ?? {})) {
    const text = Array.isArray(value) ? String(value[0] ?? '') : String(value ?? '');
    if (text) result[key.charAt(0).toLowerCase() + key.slice(1)] = text;
  }
  return result;
}
