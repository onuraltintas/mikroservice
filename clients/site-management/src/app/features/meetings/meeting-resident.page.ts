import { Component, inject, signal, ChangeDetectionStrategy } from '@angular/core';
import { ActivatedRoute } from '@angular/router';
import { LucideDynamicIcon } from '@lucide/angular';
import { ApiService } from '../../core/api.service';
import { ResidentMeeting } from '../../core/models';
import { saveBlob } from '../../core/format';
import { errorText } from '../../core/session.service';
import { ToastService } from '../../core/toast.service';
import { EmptyStateComponent } from '../../ui/empty-state.component';
import { PageHeaderComponent } from '../../ui/page-header.component';
import { kindText, meetingWhen } from './meeting-format';

/** 19.12.2026: a general assembly as residents see it: date, place, agenda, the call letter and, once published, the minutes. */
@Component({
  selector: 'app-meeting-resident',
  imports: [LucideDynamicIcon, PageHeaderComponent, EmptyStateComponent],
  changeDetection: ChangeDetectionStrategy.Eager,
  template: `
    <div class="page">
      @if (m(); as mt) {
        <app-page-header [title]="kind(mt.kind) + ' genel kurul'" [subtitle]="mt.title" icon="gavel" module="m-announce" />
        <div class="card card-pad stack">
          <p><span class="muted">Tarih ve saat:&nbsp;</span><b>{{ when(mt.firstAt) }}</b></p>
          <p><span class="muted">Yer:&nbsp;</span><b>{{ mt.firstPlace }}</b></p>
          @if (mt.secondAt) { <p class="text-sm"><span class="muted">Yeter sayı sağlanamazsa:</span> {{ when(mt.secondAt) }}, {{ mt.secondPlace || mt.firstPlace }}</p> }
        </div>
        <div class="card card-pad">
          <p class="font-semibold mb-2">Gündem</p>
          <ol class="list-decimal pl-5 stack gap-1 text-sm">@for (a of mt.agenda; track $index) { <li>{{ a }}</li> }</ol>
        </div>
        <div class="row flex-wrap gap-2">
          <button class="btn btn-secondary" (click)="pdf('call')" [disabled]="busy()"><svg lucideIcon="file-down"></svg>Çağrı yazısını indir</button>
          @if (mt.decisionsPublished) { <button class="btn btn-primary" (click)="pdf('minutes')" [disabled]="busy()"><svg lucideIcon="file-down"></svg>Tutanağı indir</button> }
        </div>
      } @else if (missing()) {
        <div class="card"><app-empty title="Toplantı bulunamadı" text="Toplantı henüz duyurulmamış ya da kaldırılmış olabilir." icon="gavel" module="m-announce" /></div>
      } @else { <div class="skeleton h-48"></div> }
    </div>
  `
})
export class MeetingResidentPage {
  private readonly api = inject(ApiService);
  private readonly toast = inject(ToastService);
  private readonly id = inject(ActivatedRoute).snapshot.paramMap.get('id')!;
  readonly m = signal<ResidentMeeting | null>(null);
  readonly missing = signal(false);
  readonly busy = signal(false);
  readonly kind = kindText;
  readonly when = meetingWhen;

  constructor() {
    this.api.residentMeeting(this.id).subscribe({ next: m => this.m.set(m), error: () => this.missing.set(true) });
  }

  pdf(kind: 'call' | 'minutes'): void {
    this.busy.set(true);
    this.api.download(this.api.residentMeetingPdfUrl(this.id, kind)).subscribe({
      next: b => { this.busy.set(false); saveBlob(b, kind === 'call' ? 'genel-kurul-cagri.pdf' : 'genel-kurul-tutanagi.pdf'); },
      error: e => { this.busy.set(false); this.toast.error(errorText(e)); }
    });
  }
}
