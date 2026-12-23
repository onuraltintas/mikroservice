import { Component, inject, signal, ChangeDetectionStrategy } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Router, RouterLink } from '@angular/router';
import { LucideDynamicIcon } from '@lucide/angular';
import { ApiService } from '../../core/api.service';
import { MeetingKind, MeetingSummary } from '../../core/models';
import { SessionService, errorText } from '../../core/session.service';
import { ToastService } from '../../core/toast.service';
import { EmptyStateComponent } from '../../ui/empty-state.component';
import { ModalComponent } from '../../ui/modal.component';
import { PageHeaderComponent } from '../../ui/page-header.component';
import { fromLocalInput, kindText, meetingWhen, statusChip, statusText } from './meeting-format';

/**
 * 19.12.2026: the site's general assemblies. Each one carries its call, the hand-delivery list, the attendance (hazirun)
 * list, votes and minutes; every step is optional, the documents print at any time.
 */
@Component({
  selector: 'app-meetings',
  imports: [FormsModule, RouterLink, LucideDynamicIcon, PageHeaderComponent, EmptyStateComponent, ModalComponent],
  changeDetection: ChangeDetectionStrategy.Eager,
  template: `
    <div class="page">
      <app-page-header title="Genel kurul" subtitle="Toplantı çağrısı, teslim listesi, hazirun cetveli, oylama ve tutanak" icon="gavel" module="m-announce">
        @if (session.isManager()) {
          <button class="btn btn-primary" (click)="openNew()"><svg lucideIcon="plus"></svg>Yeni toplantı</button>
        }
      </app-page-header>

      @if (!loaded()) {
        <div class="skeleton h-32"></div>
      } @else if (rows().length === 0) {
        <app-empty title="Henüz genel kurul yok" text="Yeni toplantı oluşturduğunuzda çağrı yazısı, teslim listesi ve hazirun cetveli hazır olur." icon="gavel" module="m-announce" />
      } @else {
        <div class="stack">
          @for (m of rows(); track m.id) {
            <a class="card card-pad row gap-3 items-center hover:border-[var(--c-brand)]" [routerLink]="['/panel/yonetim/genel-kurul', m.id]">
              <span class="icon-tile"><svg lucideIcon="gavel"></svg></span>
              <div class="min-w-0 flex-1">
                <p class="font-semibold truncate">{{ m.title }}</p>
                <p class="text-sm muted">{{ kind(m.kind) }} · {{ when(m.firstAt) }} · {{ m.firstPlace }}</p>
              </div>
              <span class="chip" [class]="chip(m.status)">{{ status(m.status) }}</span>
              <svg lucideIcon="chevron-right" class="size-4 muted"></svg>
            </a>
          }
        </div>
      }
    </div>

    <app-modal [open]="formOpen()" title="Yeni genel kurul" subtitle="Gündem standart maddelerle gelir; sonra değiştirebilirsiniz" (closed)="formOpen.set(false)">
      <div class="stack">
        <div class="grid sm:grid-cols-2 gap-3">
          <div class="field"><label for="mk">Toplantı türü</label>
            <select id="mk" class="input" [(ngModel)]="form.kind">
              <option [ngValue]="Kind.Ordinary">Olağan</option>
              <option [ngValue]="Kind.Extraordinary">Olağanüstü</option>
            </select></div>
          <div class="field"><label for="mt">Başlık</label><input id="mt" class="input" [(ngModel)]="form.title" maxlength="200" /></div>
          <div class="field"><label for="m1">1. toplantı tarihi ve saati</label><input id="m1" class="input" type="datetime-local" [(ngModel)]="form.firstAt" /></div>
          <div class="field"><label for="m1p">Yeri</label><input id="m1p" class="input" [(ngModel)]="form.firstPlace" placeholder="Ör. H Blok toplantı salonu" maxlength="300" /></div>
          <div class="field"><label for="m2">2. toplantı (çoğunluk sağlanamazsa)</label><input id="m2" class="input" type="datetime-local" [(ngModel)]="form.secondAt" /></div>
          <div class="field"><label for="m2p">2. toplantı yeri</label><input id="m2p" class="input" [(ngModel)]="form.secondPlace" placeholder="Boş bırakılırsa aynı yer" maxlength="300" /></div>
        </div>
        <div class="row justify-end gap-2">
          <button class="btn btn-ghost" (click)="formOpen.set(false)">Vazgeç</button>
          <button class="btn btn-primary" (click)="create()" [disabled]="saving()">{{ saving() ? 'Kaydediliyor…' : 'Oluştur' }}</button>
        </div>
      </div>
    </app-modal>
  `
})
export class MeetingsPage {
  protected readonly api = inject(ApiService);
  protected readonly session = inject(SessionService);
  private readonly toast = inject(ToastService);
  private readonly router = inject(Router);

  protected readonly Kind = MeetingKind;
  readonly rows = signal<MeetingSummary[]>([]);
  readonly loaded = signal(false);
  readonly formOpen = signal(false);
  readonly saving = signal(false);
  form = this.blank();

  readonly kind = kindText;
  readonly when = meetingWhen;
  readonly status = statusText;
  readonly chip = statusChip;

  constructor() {
    this.api.meetings().subscribe({
      next: r => { this.rows.set(r); this.loaded.set(true); },
      error: e => { this.loaded.set(true); this.toast.error(errorText(e)); }
    });
  }

  private blank() {
    return { kind: MeetingKind.Ordinary, title: `${new Date().getFullYear()} Olağan Genel Kurul`, firstAt: '', firstPlace: '', secondAt: '', secondPlace: '' };
  }

  openNew(): void { this.form = this.blank(); this.formOpen.set(true); }

  create(): void {
    const f = this.form;
    if (!f.title.trim() || !f.firstAt || !f.firstPlace.trim()) { this.toast.error('Başlık, 1. toplantı tarihi ve yeri zorunludur.'); return; }
    this.saving.set(true);
    this.api.meetingAgendaDefaults().subscribe({
      next: agenda => this.api.createMeeting({
        kind: f.kind, title: f.title.trim(), firstAt: fromLocalInput(f.firstAt)!, firstPlace: f.firstPlace.trim(),
        secondAt: fromLocalInput(f.secondAt), secondPlace: f.secondPlace.trim() || null, callText: null, agenda
      }).subscribe({
        next: m => { this.saving.set(false); this.formOpen.set(false); this.toast.success('Toplantı oluşturuldu.'); this.router.navigate(['/panel/yonetim/genel-kurul', m.id]); },
        error: e => { this.saving.set(false); this.toast.error(errorText(e)); }
      }),
      error: e => { this.saving.set(false); this.toast.error(errorText(e)); }
    });
  }
}
