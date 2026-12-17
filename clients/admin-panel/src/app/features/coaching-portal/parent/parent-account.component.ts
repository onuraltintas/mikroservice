import { NgTemplateOutlet } from '@angular/common';
import { ChangeDetectionStrategy, Component, OnInit, computed, inject, signal } from '@angular/core';
import { AccountErasureNoteComponent } from '../layout/account-erasure-note.component';
import { StudentDataExportComponent } from '../pages/student-data-export.component';
import { CoachingParentService, ParentAssignmentAlert, ParentWeeklyEmail } from './coaching-parent.service';

/**
 * V4 (01.11.2026): Bildirim tercihleri for a parent — the weekly summary e-mail on or off (notification category
 * ParentSummary). The in-app summary still lands on Bildirimler.
 * 17.12.2026: also the notices about the child's new, graded and overdue assignments, each in the app and by e-mail,
 * and the institution's announcements.
 */
@Component({
  selector: 'app-parent-notification-settings',
  standalone: true,
  imports: [NgTemplateOutlet],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `<div class="cs-account" aria-labelledby="parent-settings-title">
    <header>
      <h1 id="parent-settings-title">Bildirim tercihleri</h1>
      <p>Hangi haberleri uygulamada ve e-postayla almak istediğini seç.</p>
    </header>
    <section aria-labelledby="parent-weekly-title">
      <h2 id="parent-weekly-title">Haftalık özet</h2>
      <p>Her hafta tek bir e-posta: Koçluk ve Hızlı okuma bölümleriyle. Yalnızca çocuğunun kullandığı ve seninle paylaştığı bölümler yer alır; paylaşılan bir bölüm yoksa e-posta gönderilmez.</p>
      @if (error()) { <p class="cp-alert" role="alert">{{ error() }}</p> }
      @if (saved()) { <p class="cp-success" role="status">{{ saved() }}</p> }
      @if (choice(); as current) {
        <label class="cp-switch">
          <input type="checkbox" role="switch" [checked]="current.email" [disabled]="saving()" (change)="toggle($event)" />
          <span class="cp-switch-text"><strong>Haftalık özet e-postası</strong><small>{{ current.email ? 'Açık: özet e-postayla da gelir.' : 'Kapalı: özet yalnızca Bildirimler sayfasında görünür.' }}</small></span>
        </label>
      } @else if (loading()) { <p class="cp-muted" role="status">Tercihin yükleniyor…</p> }
      @else if (!error()) { <p class="cp-muted">Bu tercih şu an değiştirilemiyor.</p> }
    </section>
    @if (assignmentAlerts().length || alertError()) {
      <section aria-labelledby="parent-assignments-title" data-testid="assignment-alerts">
        <h2 id="parent-assignments-title">Ödev bildirimleri</h2>
        <p>Yalnızca Koçluk bilgilerini seninle paylaşan çocuğunun ödevleri için gönderilir.</p>
        @if (alertError()) { <p class="cp-alert" role="alert">{{ alertError() }}</p> }
        @if (alertSaved()) { <p class="cp-success" role="status">{{ alertSaved() }}</p> }
        @for (alert of assignmentAlerts(); track alert.category) { <ng-container *ngTemplateOutlet="channels; context: { $implicit: alert }" /> }
      </section>
    }
    @if (announcementAlerts().length) {
      <section aria-labelledby="parent-announcement-title" data-testid="announcement-alerts">
        <h2 id="parent-announcement-title">Kurumdan gelenler</h2>
        <p>Bildirimi kapatsan da duyurular Mesajlar sayfasındaki “Kurum duyurularını gör” bağlantısında durur.</p>
        @for (alert of announcementAlerts(); track alert.category) { <ng-container *ngTemplateOutlet="channels; context: { $implicit: alert }" /> }
      </section>
    }
    <ng-template #channels let-alert>
      <div role="group" [attr.aria-label]="alert.label">
        <h3>{{ alert.label }}</h3>
        <label class="cp-switch">
          <input type="checkbox" role="switch" [checked]="alert.inApp" [disabled]="savingAlert()" (change)="toggleAlert(alert, 'inApp', $event)" [attr.data-testid]="'app-' + alert.category" />
          <span class="cp-switch-text"><strong>Uygulamada</strong></span>
        </label>
        <label class="cp-switch">
          <input type="checkbox" role="switch" [checked]="alert.email" [disabled]="savingAlert()" (change)="toggleAlert(alert, 'email', $event)" [attr.data-testid]="'email-' + alert.category" />
          <span class="cp-switch-text"><strong>E-postayla</strong></span>
        </label>
      </div>
    </ng-template>
  </div>`
})
export class ParentNotificationSettingsComponent implements OnInit {
  private readonly service = inject(CoachingParentService);
  readonly choice = signal<ParentWeeklyEmail | null>(null);
  readonly loading = signal(true);
  readonly saving = signal(false);
  readonly error = signal<string | null>(null);
  readonly saved = signal<string | null>(null);

  readonly alerts = signal<ParentAssignmentAlert[]>([]);
  readonly assignmentAlerts = computed(() => this.alerts().filter(x => x.category !== 'ParentAnnouncement'));
  readonly announcementAlerts = computed(() => this.alerts().filter(x => x.category === 'ParentAnnouncement'));
  readonly savingAlert = signal(false);
  readonly alertError = signal<string | null>(null);
  readonly alertSaved = signal<string | null>(null);

  ngOnInit(): void {
    this.service.getAssignmentAlerts().subscribe({
      next: alerts => this.alerts.set(alerts),
      error: () => this.alertError.set('Ödev ve duyuru bildirimi tercihlerin yüklenemedi. Sayfayı yenileyip yeniden dene.')
    });
    this.service.getWeeklyEmail().subscribe({
      next: choice => { this.choice.set(choice); this.loading.set(false); },
      error: () => { this.loading.set(false); this.error.set('Bildirim tercihin yüklenemedi. Sayfayı yenileyip yeniden dene.'); }
    });
  }

  toggleAlert(alert: ParentAssignmentAlert, channel: 'inApp' | 'email', event: Event) {
    const input = event.target as HTMLInputElement;
    this.savingAlert.set(true); this.alertError.set(null); this.alertSaved.set(null);
    this.service.setAssignmentAlert({ ...alert, [channel]: input.checked }).subscribe({
      next: alerts => { this.alerts.set(alerts); this.savingAlert.set(false); this.alertSaved.set('Tercihin kaydedildi.'); },
      error: () => { input.checked = alert[channel]; this.savingAlert.set(false); this.alertError.set('Tercihin kaydedilemedi. Yeniden dene.'); }
    });
  }

  toggle(event: Event) {
    const current = this.choice(); if (!current) return;
    const next = { ...current, email: (event.target as HTMLInputElement).checked };
    this.saving.set(true); this.error.set(null); this.saved.set(null);
    this.service.setWeeklyEmail(next).subscribe({
      next: result => { this.choice.set(result ?? next); this.saving.set(false); this.saved.set('Tercihin kaydedildi.'); },
      error: () => { this.saving.set(false); this.choice.set({ ...current }); this.error.set('Tercihin kaydedilemedi. Yeniden dene.'); }
    });
  }
}

/** V4: Kişisel verilerim for a parent — the Coaching data they created themselves (KVKK). */
@Component({
  selector: 'app-parent-personal-data',
  standalone: true,
  imports: [StudentDataExportComponent, AccountErasureNoteComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `<div class="cs-account" aria-labelledby="parent-data-title">
    <header>
      <h1 id="parent-data-title">Kişisel verilerim</h1>
      <p>Veli hesabınla oluşturduğun bilgilerin bir kopyasını istediğin zaman indirebilirsin.</p>
    </header>
    <section aria-label="Verilerimi indir"><app-student-data-export audience="parent" /></section>
    <app-account-erasure-note />
  </div>`
})
export class ParentPersonalDataComponent {}
