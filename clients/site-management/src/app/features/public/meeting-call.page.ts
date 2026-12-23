import { HttpClient } from '@angular/common/http';
import { Component, OnInit, inject, input, signal, ChangeDetectionStrategy } from '@angular/core';
import { LucideDynamicIcon } from '@lucide/angular';
import { PublicMeetingCall } from '../../core/models';
import { kindText, meetingWhen } from '../meetings/meeting-format';

/**
 * 19.12.2026: a general assembly call opened from the personal link (/gk/{token}) sent by e-mail or SMS to owners who
 * have no app account. No sign-in; the link expires three months after the meeting. Shows no personal data.
 */
@Component({
  selector: 'app-meeting-call',
  imports: [LucideDynamicIcon],
  changeDetection: ChangeDetectionStrategy.Eager,
  template: `
    @if (state() === 'loading') {
      <div class="stack"><div class="skeleton h-8 w-2/3"></div><div class="skeleton h-32"></div></div>
    } @else if (state() === 'gone') {
      <div class="text-center stack items-center">
        <span class="icon-tile m-ticket" style="width:4rem;height:4rem;border-radius:20px"><svg lucideIcon="circle-x"></svg></span>
        <h1>Bağlantı geçersiz</h1>
        <p class="muted">{{ message() }}</p>
      </div>
    } @else if (call(); as c) {
      <div class="stack">
        <div><p class="text-sm muted">{{ c.siteName }}</p><h1>{{ kind(c.kind) }} genel kurul toplantısı</h1></div>
        <div class="card card-pad stack" style="box-shadow:none">
          <p><span class="muted">Tarih ve saat:&nbsp;</span><b>{{ when(c.firstAt) }}</b></p>
          <p><span class="muted">Yer:&nbsp;</span><b>{{ c.firstPlace }}</b></p>
          @if (c.secondAt) {
            <p class="text-sm muted">İlk toplantıda yeter sayı sağlanamazsa ikinci toplantı:</p>
            <p><b>{{ when(c.secondAt) }}</b>, {{ c.secondPlace || c.firstPlace }}</p>
          }
        </div>
        <div class="card card-pad" style="box-shadow:none">
          <p class="font-semibold mb-2">Gündem</p>
          <ol class="list-decimal pl-5 stack gap-1 text-sm">
            @for (a of c.agenda; track $index) { <li>{{ a }}</li> }
          </ol>
        </div>
        <a class="btn btn-primary btn-block" [href]="pdfUrl()" download="genel-kurul-cagri.pdf"><svg lucideIcon="file-down"></svg>Çağrı yazısını indir (PDF)</a>
        <p class="text-xs muted text-center">Toplantıya katılamayacaksanız yazılı vekâletname ile bir vekil gönderebilirsiniz.</p>
      </div>
    }
  `
})
export class MeetingCallPage implements OnInit {
  private readonly http = inject(HttpClient);
  readonly token = input.required<string>();
  readonly call = signal<PublicMeetingCall | null>(null);
  readonly state = signal<'loading' | 'ok' | 'gone'>('loading');
  readonly message = signal('Bağlantının süresi dolmuş ya da yanlış yazılmış. Site yönetimine başvurabilirsiniz.');
  readonly kind = kindText;
  readonly when = meetingWhen;

  private get base(): string { return `/api/site-management/v1/public/meeting-call/${encodeURIComponent(this.token())}`; }
  pdfUrl(): string { return `${this.base}/pdf`; }

  ngOnInit(): void {
    this.http.get<PublicMeetingCall>(this.base).subscribe({
      next: c => { this.call.set(c); this.state.set('ok'); },
      error: e => { if (typeof e?.error?.message === 'string') this.message.set(e.error.message); this.state.set('gone'); }
    });
  }
}
