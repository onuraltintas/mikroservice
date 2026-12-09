import { DecimalPipe } from '@angular/common';
import { Component, DestroyRef, OnInit, computed, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormsModule } from '@angular/forms';
import { catchError, finalize, forkJoin, of } from 'rxjs';
import { AI_HOSTING_NAMES, AiAdminService, AiBudget, AiUsage, aiError } from '../../core/services/ai-admin.service';

/**
 * ADR-005: "Kullanım ve maliyet". Every model call is one row in ai-service's ledger; this page sums them by job and model
 * and shows this month's cloud spending against the monthly budget (when it is spent, cloud calls stop and our own
 * server keeps working).
 */
@Component({
  selector: 'app-ai-usage-page', standalone: true, imports: [FormsModule, DecimalPipe],
  template: `<section class="ai" aria-labelledby="ai-usage-title">
    <h2 id="ai-usage-title">Kullanım ve maliyet</h2>
    <p>Her model çağrısı kaydedilir. Bulut API harcaması aylık bütçeye ulaşınca bulut çağrıları durur; kendi sunucumuz çalışmaya devam eder.</p>
    <form class="form" (ngSubmit)="load()">
      <label>Başlangıç<input type="date" name="from" [(ngModel)]="from"></label>
      <label>Bitiş<input type="date" name="to" [(ngModel)]="to"></label>
      <div class="actions"><button type="submit" [disabled]="loading()">Göster</button></div>
    </form>
    @if (error()) { <p role="alert">{{ error() }}</p> }
    @if (loading()) { <p role="status">Kullanım yükleniyor…</p> }

    @if (budget(); as b) {
      <div class="tile">
        <span>Bu ayın bulut API harcaması</span>
        <strong>{{ b.spent | number: '1.2-2' }} TL / {{ b.monthlyApiBudget | number: '1.0-0' }} TL</strong>
        <div class="bar" [class.over]="budgetShare() >= 100" role="img" [attr.aria-label]="'Bütçenin %' + budgetShare() + ' kadarı harcandı'">
          <span [style.width.%]="budgetShare()"></span></div>
        <span class="muted">%{{ budgetShare() }}@if (budgetShare() >= 100) { , bütçe doldu: bulut çağrıları durduruldu }</span>
      </div>
    }
    @if (usage(); as u) {
      <ul class="tiles">
        <li class="tile"><span>Çağrı</span><strong>{{ u.calls | number }}</strong><span class="muted">{{ u.failed | number }} başarısız, {{ u.refused | number }} reddedildi</span></li>
        <li class="tile"><span>Girdi jetonu</span><strong>{{ u.inputTokens | number }}</strong></li>
        <li class="tile"><span>Çıktı jetonu</span><strong>{{ u.outputTokens | number }}</strong></li>
        <li class="tile"><span>Toplam maliyet</span><strong>{{ u.cost | number: '1.2-2' }} TL</strong><span class="muted">bulut API: {{ u.apiCost | number: '1.2-2' }} TL</span></li>
      </ul>
      @if (!u.rows.length) { <p>Bu aralıkta çağrı yok.</p> } @else {
        <div class="scroll"><table>
          <caption class="muted">İş ve modele göre</caption>
          <thead><tr><th scope="col">İş</th><th scope="col">Servis</th><th scope="col">Model</th><th scope="col">Yer</th><th scope="col">Çağrı</th>
            <th scope="col">Başarısız</th><th scope="col">Girdi</th><th scope="col">Çıktı</th><th scope="col">Maliyet (TL)</th></tr></thead>
          <tbody>@for (row of u.rows; track $index) {
            <tr><td>{{ row.useKey }}</td><td>{{ row.callerService }}</td><td>{{ row.model }}<br><span class="muted">{{ row.provider }}</span></td>
              <td>{{ row.hosting ? hostingNames[row.hosting] : '' }}</td><td class="num">{{ row.calls | number }}</td><td class="num">{{ row.failed | number }}</td>
              <td class="num">{{ row.inputTokens | number }}</td><td class="num">{{ row.outputTokens | number }}</td><td class="num">{{ row.cost | number: '1.2-2' }}</td></tr>
          }</tbody>
        </table></div>
      }
    }
  </section>`,
  styleUrl: './ai.scss'
})
export class AiUsagePage implements OnInit {
  private readonly ai = inject(AiAdminService);
  private readonly destroyRef = inject(DestroyRef);
  readonly hostingNames = AI_HOSTING_NAMES;
  readonly usage = signal<AiUsage | null>(null);
  readonly budget = signal<AiBudget | null>(null);
  readonly loading = signal(false);
  readonly error = signal<string | null>(null);
  readonly budgetShare = computed(() => {
    const b = this.budget();
    return !b || b.monthlyApiBudget <= 0 ? 100 : Math.min(100, Math.round(b.spent / b.monthlyApiBudget * 100));
  });
  from = ''; to = '';

  ngOnInit() { this.load(); }

  load() {
    if (this.from && this.to && this.from > this.to) { this.error.set('Başlangıç tarihi bitişten sonra olamaz.'); return; }
    this.loading.set(true); this.error.set(null);
    // The day the person picked, whole: from its first moment to the first moment of the next day (Türkiye saati).
    // Sent in UTC: a "+03:00" in a query string would reach the server as a space.
    const from = this.from ? new Date(`${this.from}T00:00:00+03:00`).toISOString() : null;
    const to = this.to ? new Date(new Date(`${this.to}T00:00:00+03:00`).getTime() + 86_400_000).toISOString() : null;
    forkJoin({ usage: this.ai.usage(from, to), budget: this.ai.budget().pipe(catchError(() => of(null))) })
      .pipe(takeUntilDestroyed(this.destroyRef), finalize(() => this.loading.set(false))).subscribe({
        next: r => { this.usage.set(r.usage); this.budget.set(r.budget); },
        error: e => this.error.set(aiError(e, 'Kullanım yüklenemedi. Yeniden deneyin.'))
      });
  }
}
