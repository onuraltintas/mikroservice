import { HttpClient } from '@angular/common/http';
import { Component, OnInit, inject, signal, ChangeDetectionStrategy } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { LucideDynamicIcon } from '@lucide/angular';
import { JoinRequest } from '../../core/models';
import { SessionService, errorText } from '../../core/session.service';
import { ToastService } from '../../core/toast.service';
import { TrDatePipe } from '../../ui/pipes';

interface DirectoryItem { id: string; name: string; city?: string | null; district?: string | null; joinCode: string; propertyType: number; blockNames: string[]; }

@Component({
  selector: 'app-join',
  imports: [FormsModule, LucideDynamicIcon, RouterLink, TrDatePipe],
  changeDetection: ChangeDetectionStrategy.Eager,
  template: `
    <div class="max-w-2xl mx-auto page">
      <div><h1>Sitenize katılın</h1><p class="muted mt-1">Yöneticinizin verdiği katılım kodunu yazın ya da sitenizi adıyla bulun. Yönetici onayladığında borçlarınızı ve duyuruları görürsünüz.</p></div>

      @if (pending().length > 0) {
        <div class="card card-pad stack">
          <h3>Bekleyen isteklerim</h3>
          @for (r of pending(); track r.id) {
            <div class="row"><span class="icon-tile m-member"><svg lucideIcon="hourglass"></svg></span>
              <div class="flex-1"><p class="font-bold">{{ r.propertyName }}</p><p class="text-sm muted">{{ r.blockName }} {{ r.unitNumber }} · {{ r.createdAtUtc | trDate }}</p></div>
              <span class="chip chip-warning">Onay bekliyor</span></div>
          }
        </div>
      }

      <div class="card card-pad stack">
        <div class="segmented self-start"><button [class.active]="mode() === 'code'" (click)="mode.set('code')">Katılım kodu</button><button [class.active]="mode() === 'search'" (click)="mode.set('search')">Site ara</button></div>
        @if (mode() === 'code') {
          <div class="field"><label for="jc">Katılım kodu</label><input id="jc" class="input font-mono uppercase" [(ngModel)]="joinCode" placeholder="ÇINA-7K3QX2" /></div>
        } @else {
          <div class="field"><label for="q">Site adı</label>
            <div class="row"><input id="q" class="input flex-1" [(ngModel)]="query" (keyup.enter)="search()" placeholder="En az 3 harf" />
              <button class="btn btn-secondary" (click)="search()" [disabled]="query.trim().length < 3"><svg lucideIcon="search"></svg>Ara</button></div></div>
          @for (p of results(); track p.id) {
            <button type="button" class="card p-3 text-left row cursor-pointer" [style.border-color]="selected()?.id === p.id ? 'var(--c-brand)' : null" (click)="selected.set(p)">
              <span class="icon-tile m-structure"><svg lucideIcon="building-complex"></svg></span>
              <span class="flex-1"><span class="block font-bold">{{ p.name }}</span><span class="block text-sm muted">{{ p.city }} {{ p.district }} · {{ p.blockNames.join(', ') }}</span></span>
              @if (selected()?.id === p.id) { <svg lucideIcon="circle-check" style="color:var(--c-brand)"></svg> }
            </button>
          }
        }
        <div class="segmented self-start"><button [class.active]="role === 4" (click)="role = 4">Kat maliki</button><button [class.active]="role === 5" (click)="role = 5">Kiracı</button></div>
        <div class="grid grid-cols-2 gap-3">
          <div class="field"><label for="bl">Blok</label>
            @if (selected()?.blockNames?.length) { <select id="bl" class="select" [(ngModel)]="blockName">@for (b of selected()!.blockNames; track b) { <option [value]="b">{{ b }}</option> }</select> }
            @else { <input id="bl" class="input" [(ngModel)]="blockName" placeholder="A Blok" /> }</div>
          <div class="field"><label for="un">Daire no</label><input id="un" class="input" [(ngModel)]="unitNumber" placeholder="A-3" /></div>
        </div>
        <div class="field"><label for="nt">Not <span class="muted font-normal">(isteğe bağlı)</span></label><input id="nt" class="input" [(ngModel)]="note" maxlength="200" /></div>
        <button class="btn btn-primary" (click)="send()" [disabled]="busy() || !unitNumber.trim() || (mode() === 'code' ? !joinCode.trim() : !selected())"><svg lucideIcon="send"></svg>Katılım isteği gönder</button>
      </div>
      <p class="text-sm muted text-center">Siteniz listede yok mu? Yöneticiniz OnAl Site Takip kullanmıyorsa <a routerLink="/iletisim">bize yazın</a>.</p>
    </div>
  `
})
export class JoinPage implements OnInit {
  private readonly http = inject(HttpClient);
  private readonly toast = inject(ToastService);
  readonly session = inject(SessionService);
  readonly mode = signal<'code' | 'search'>('code');
  readonly results = signal<DirectoryItem[]>([]);
  readonly selected = signal<DirectoryItem | null>(null);
  readonly pending = signal<JoinRequest[]>([]);
  readonly busy = signal(false);
  joinCode = ''; query = ''; role = 4; blockName = ''; unitNumber = ''; note = '';

  ngOnInit(): void { this.loadPending(); }

  loadPending(): void {
    this.http.get<{ pendingJoinRequests: JoinRequest[] }>('/api/site-management/v1/me/onboarding-state')
      .subscribe({ next: s => this.pending.set(s.pendingJoinRequests ?? []), error: () => {} });
  }

  search(): void {
    this.http.get<DirectoryItem[]>('/api/site-management/v1/properties/directory', { params: { q: this.query.trim() } })
      .subscribe({ next: r => { this.results.set(r); if (r.length === 0) this.toast.info('Bu adla bir site bulunamadı.'); }, error: e => this.toast.error(errorText(e)) });
  }

  send(): void {
    this.busy.set(true);
    this.http.post('/api/site-management/v1/join-requests', {
      propertyId: this.mode() === 'search' ? this.selected()?.id : null, joinCode: this.mode() === 'code' ? this.joinCode.trim().toLocaleUpperCase('tr') : null,
      requestedRole: this.role, blockName: this.blockName.trim() || null, unitNumber: this.unitNumber.trim(), note: this.note.trim() || null
    }).subscribe({
      next: () => { this.busy.set(false); this.toast.success('İsteğiniz yöneticiye gönderildi.'); this.unitNumber = ''; this.loadPending(); },
      error: e => { this.busy.set(false); this.toast.error(errorText(e)); }
    });
  }
}
