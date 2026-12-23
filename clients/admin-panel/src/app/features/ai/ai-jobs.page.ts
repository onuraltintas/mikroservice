import { DatePipe } from '@angular/common';
import { Component, DestroyRef, OnInit, inject, signal, ChangeDetectionStrategy } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormsModule } from '@angular/forms';
import { finalize } from 'rxjs';
import { AiAdminService, AiJob, AiJobPage, AiJobStatus, aiError } from '../../core/services/ai-admin.service';

const STATUS_NAMES: Record<AiJobStatus, string> = { Queued: 'Sırada', Running: 'Çalışıyor', Completed: 'Bitti', Failed: 'Başarısız', Cancelled: 'İptal edildi' };

/**
 * ADR-005 (A2): "İş kuyruğu". Work that services hand over to be done later. A person's request runs ahead of bulk work;
 * a queued job can be cancelled, a started one cannot (its call is already paid for).
 */
@Component({
  selector: 'app-ai-jobs-page', standalone: true, imports: [FormsModule, DatePipe],
  template: `<section class="ai" aria-labelledby="ai-jobs-title">
    <h2 id="ai-jobs-title">İş kuyruğu</h2>
    <p>Servislerin sonradan alınmak üzere bıraktığı işler. Bekleyen bir kişinin isteği toplu işlerin önüne geçer.</p>
    <form class="form" (ngSubmit)="load()">
      <label>Durum<select name="status" [(ngModel)]="status" (ngModelChange)="load()">
        <option value="">Hepsi</option>@for (s of statuses; track s) { <option [value]="s">{{ names[s] }}</option> }</select></label>
      <div class="actions"><button type="submit" [disabled]="loading()">Yenile</button></div>
    </form>
    @if (error()) { <p role="alert">{{ error() }}</p> }
    @if (loading()) { <p role="status">Yükleniyor…</p> }
    @if (page(); as p) {
      <ul class="tiles"><li class="tile"><span>Sırada</span><strong>{{ p.queued }}</strong></li><li class="tile"><span>Çalışıyor</span><strong>{{ p.running }}</strong></li></ul>
      @if (!p.items.length) { <p>Bu durumda iş yok.</p> } @else {
        <div class="scroll"><table>
          <thead><tr><th scope="col">İş</th><th scope="col">Servis</th><th scope="col">Öncelik</th><th scope="col">Durum</th><th scope="col">Verildi</th>
            <th scope="col">Bitti</th><th scope="col">İşlem</th></tr></thead>
          <tbody>@for (job of p.items; track job.id) {
            <tr><td>{{ job.useKey }}@if (job.correlationId) { <br><span class="muted">{{ job.correlationId }}</span> }</td><td>{{ job.callerService }}</td>
              <td>{{ job.priority === 'Live' ? 'Bekleyen kişi' : 'Toplu' }}</td>
              <td>{{ names[job.status] }}@if (job.errorMessage) { <br><span class="muted">{{ job.errorMessage }}</span> }</td>
              <td>{{ job.createdAt | date: 'dd.MM.yyyy HH:mm' }}</td><td>{{ job.finishedAt | date: 'dd.MM.yyyy HH:mm' }}</td>
              <td>@if (job.status === 'Queued') { <button type="button" [disabled]="loading()" (click)="cancel(job)">İptal et</button> }</td></tr>
          }</tbody>
        </table></div>
      }
    }
  </section>`,
  changeDetection: ChangeDetectionStrategy.Eager,
  styleUrl: './ai.scss'
})
export class AiJobsPage implements OnInit {
  private readonly ai = inject(AiAdminService);
  private readonly destroyRef = inject(DestroyRef);
  readonly statuses: AiJobStatus[] = ['Queued', 'Running', 'Completed', 'Failed', 'Cancelled'];
  readonly names = STATUS_NAMES;
  readonly page = signal<AiJobPage | null>(null);
  readonly loading = signal(false);
  readonly error = signal<string | null>(null);
  status: AiJobStatus | '' = '';

  ngOnInit() { this.load(); }

  load() {
    this.loading.set(true); this.error.set(null);
    this.ai.jobs(this.status || null).pipe(takeUntilDestroyed(this.destroyRef), finalize(() => this.loading.set(false))).subscribe({
      next: page => this.page.set(page), error: e => this.error.set(aiError(e, 'İşler yüklenemedi. Yeniden deneyin.'))
    });
  }

  cancel(job: AiJob) {
    this.ai.cancelJob(job.id).pipe(takeUntilDestroyed(this.destroyRef)).subscribe({ next: () => this.load(), error: e => this.error.set(aiError(e, 'İş iptal edilemedi.')) });
  }
}
