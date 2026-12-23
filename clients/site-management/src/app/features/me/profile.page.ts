import { Component, OnInit, inject, signal, ChangeDetectionStrategy } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { LucideDynamicIcon } from '@lucide/angular';
import { ApiService } from '../../core/api.service';
import { NotificationPreferences, ROLE_LABEL } from '../../core/models';
import { SessionService, errorText } from '../../core/session.service';
import { ThemeService } from '../../core/theme.service';
import { ToastService } from '../../core/toast.service';
import { PageHeaderComponent } from '../../ui/page-header.component';
import { CATEGORY } from './inbox.page';

const MANDATORY = ['borc', 'hatirlatma', 'odeme'];

@Component({
  selector: 'app-profile',
  imports: [FormsModule, LucideDynamicIcon, PageHeaderComponent],
  changeDetection: ChangeDetectionStrategy.Eager,
  template: `
    <div class="page max-w-3xl">
      <app-page-header title="Profilim" [subtitle]="session.profile()?.email ?? null" icon="user-round" module="m-member" />

      <div class="card card-pad stack">
        <h2>Kişisel bilgiler</h2>
        <div class="grid sm:grid-cols-2 gap-3">
          <div class="field"><label for="fn">Ad soyad</label><input id="fn" class="input" [(ngModel)]="fullName" /></div>
          <div class="field"><label for="ph">Cep telefonu</label><input id="ph" class="input" type="tel" [(ngModel)]="phone" /></div>
        </div>
        <div class="row">
          <span class="label">Tema</span>
          <div class="segmented"><button [class.active]="theme.mode() === 'light'" (click)="theme.mode() !== 'light' && theme.toggle()"><svg lucideIcon="sun" class="size-4 inline"></svg> Açık</button>
            <button [class.active]="theme.mode() === 'dark'" (click)="theme.mode() !== 'dark' && theme.toggle()"><svg lucideIcon="moon" class="size-4 inline"></svg> Koyu</button></div>
          <span class="spacer"></span>
          <button class="btn btn-primary" (click)="saveProfile()" [disabled]="busy()">Kaydet</button>
        </div>
      </div>

      @if (session.properties().length > 0) {
        <div class="card card-pad stack">
          <h2>Sitelerim</h2>
          @for (p of session.properties(); track p.id) {
            <div class="row"><span class="icon-tile m-structure"><svg lucideIcon="building-complex"></svg></span>
              <div class="flex-1"><p class="font-bold">{{ p.name }}</p><p class="text-sm muted">{{ roles(p.userRoles) }}</p></div>
              @if (p.id !== session.propertyId()) { <button class="btn btn-sm btn-secondary" (click)="session.select(p.id)">Bu siteye geç</button> } @else { <span class="chip chip-brand">Etkin</span> }</div>
          }
        </div>
      }

      <div class="card card-pad stack" id="bildirim-tercihleri">
        <h2>Bildirim tercihleri</h2>
        <p class="muted text-sm">Uygulama içi bildirimler her zaman gelir. Borç, hatırlatma ve ödeme mesajları önemli olduğu için kapatılamaz; yalnız kanalını seçebilirsiniz.
          SMS, siteniz açtıysa ve profilinizde cep telefonu varsa gelir; dilediğiniz konuda kapatabilirsiniz.</p>
        @if (prefs(); as p) {
          <div class="table-wrap">
            <table class="table">
              <thead><tr><th>Konu</th><th class="right">Telefon bildirimi</th><th class="right">E-posta</th><th class="right">SMS</th></tr></thead>
              <tbody>
                @for (c of p.categories; track c) {
                  <tr>
                    <td><span class="row gap-2" [class]="cat(c).module"><svg [lucideIcon]="cat(c).icon" class="size-4" style="color:var(--accent)"></svg>{{ cat(c).label }}</span></td>
                    <td class="right"><label class="switch justify-end"><input type="checkbox" [checked]="!p.pushOff.includes(c)" [disabled]="mandatory(c)" (change)="toggle('pushOff', c)" [attr.aria-label]="cat(c).label + ' telefon bildirimi'" /></label></td>
                    <td class="right"><label class="switch justify-end"><input type="checkbox" [checked]="!p.emailOff.includes(c)" [disabled]="mandatory(c)" (change)="toggle('emailOff', c)" [attr.aria-label]="cat(c).label + ' e-posta'" /></label></td>
                    <td class="right">@if (p.smsCategories?.includes(c)) {
                      <label class="switch justify-end"><input type="checkbox" [checked]="!(p.smsOff ?? []).includes(c)" (change)="toggle('smsOff', c)" [attr.aria-label]="cat(c).label + ' SMS'" /></label>
                    } @else { <span class="muted">—</span> }</td>
                  </tr>
                }
              </tbody>
            </table>
          </div>
          <label class="switch"><input type="checkbox" [checked]="p.quietHours" (change)="p.quietHours = !p.quietHours; savePrefs()" /><span>Sessiz saatler (22:00–08:00 arası telefon bildirimleri sabah gelir)</span></label>
        } @else { <div class="skeleton h-40"></div> }
      </div>
    </div>
  `
})
export class ProfilePage implements OnInit {
  readonly session = inject(SessionService);
  readonly theme = inject(ThemeService);
  private readonly api = inject(ApiService);
  private readonly toast = inject(ToastService);
  fullName = this.session.profile()?.fullName ?? '';
  phone = this.session.profile()?.phoneNumber ?? '';
  readonly busy = signal(false);
  readonly prefs = signal<NotificationPreferences | null>(null);

  ngOnInit(): void { this.api.preferences().subscribe(p => this.prefs.set(p)); }
  cat(c: string) { return CATEGORY[c] ?? { label: c, icon: 'bell', module: 'm-notice' }; }
  mandatory(c: string): boolean { return MANDATORY.includes(c); }
  roles(r: number[]): string { return r.map(x => ROLE_LABEL[x]).join(' · '); }

  toggle(list: 'pushOff' | 'emailOff' | 'smsOff', c: string): void {
    const p = this.prefs()!;
    const current = p[list] ?? [];
    p[list] = current.includes(c) ? current.filter(x => x !== c) : [...current, c];
    this.savePrefs();
  }

  savePrefs(): void {
    this.api.savePreferences(this.prefs()!).subscribe({ next: p => { this.prefs.set(p); this.toast.success('Tercihleriniz kaydedildi.'); }, error: e => this.toast.error(errorText(e)) });
  }

  saveProfile(): void {
    this.busy.set(true);
    this.session.completeProfile({ fullName: this.fullName.trim(), phoneNumber: this.phone.trim() || null, preferredTheme: this.theme.mode(), acceptKvkk: true, autoAcceptPendingInvitations: false })
      .subscribe({ next: () => { this.busy.set(false); this.toast.success('Profiliniz güncellendi.'); }, error: e => { this.busy.set(false); this.toast.error(errorText(e)); } });
  }
}
