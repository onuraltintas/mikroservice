import { CommonModule } from '@angular/common';
import { trMoney } from '../../../../../../shared/utils/tr-number';
import { Component, OnInit, inject, signal, ChangeDetectionStrategy } from '@angular/core';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { firstValueFrom } from 'rxjs';
import { CoachingFee, CoachingFinanceService, CoachingPaymentPage } from '../../../core/services/coaching-finance.service';
import { CoachingDatePipe } from '../coaching-labels';

/** Roadmap O12: one coaching fee with its instalments and payment history, at its own address. */
@Component({
  selector: 'app-student-fee-detail',
  standalone: true,
  imports: [CommonModule, RouterLink, CoachingDatePipe],
  changeDetection: ChangeDetectionStrategy.Eager,
  template: `
    <section class="space-y-4" aria-labelledby="fee-detail-title">
      <a routerLink="/coaching-portal/account/payments" fragment="ucretler" class="cs-back">Ödemeler</a>
      @if (error()) { <p role="alert" class="rounded-xl border border-(--ui-danger-soft) bg-(--ui-danger-soft) p-4 text-sm text-(--ui-danger)">{{ error() }}</p> }
      @if (loading()) { <p role="status">Ücret yükleniyor…</p> }
      @if (fee(); as item) {
        <header>
          <h1 id="fee-detail-title" class="text-2xl font-bold tracking-tight">{{ item.title }}</h1>
          <p class="mt-1 text-sm text-(--ui-text-muted)">{{ item.isCancelled ? 'İptal edildi' : item.balance === 0 ? 'Borç kapandı' : 'Açık ücret' }}, {{ item.institutionId ? 'Kurum koçluğu' : 'Bağımsız koçluk' }}</p>
        </header>
        <dl class="grid grid-cols-2 gap-3 sm:grid-cols-4">
          <div class="rounded-xl border border-(--ui-border) p-3"><dt class="text-xs text-(--ui-text-muted)">Toplam</dt><dd class="font-semibold">{{ money(item.totalAmount) }}</dd></div>
          <div class="rounded-xl border border-(--ui-border) p-3"><dt class="text-xs text-(--ui-text-muted)">Ödenen</dt><dd class="font-semibold">{{ money(item.paidAmount) }}</dd></div>
          <div class="rounded-xl border border-(--ui-border) p-3"><dt class="text-xs text-(--ui-text-muted)">Kalan</dt><dd class="font-semibold">{{ money(item.balance) }}</dd></div>
          <div class="rounded-xl border border-(--ui-border) p-3"><dt class="text-xs text-(--ui-text-muted)">Vadesi geçen</dt><dd class="font-semibold">{{ money(item.overdueAmount) }}</dd></div>
        </dl>
        @if (item.isCancelled) { <p class="text-sm">İptal gerekçesi: {{ item.cancellationReason }}</p> }
        <section aria-labelledby="installments-heading">
          <h2 id="installments-heading" class="font-semibold">Taksitler</h2>
          <ol class="mt-2 space-y-2">
            @for (part of item.installments; track part.id) {
              <li class="flex flex-wrap justify-between gap-2 rounded-xl border border-(--ui-border) p-3 text-sm" [class.border-(--ui-danger)]="part.isOverdue">
                <span>{{ part.sequence }}. taksit, {{ part.dueOn | coachingDate }}</span>
                <span>{{ money(part.amount) }}, Kalan {{ money(part.balance) }}{{ part.isOverdue ? ', Vadesi geçti' : '' }}</span>
              </li>
            }
          </ol>
        </section>
        <section aria-labelledby="payments-heading">
          <h2 id="payments-heading" class="font-semibold">Ödemeler</h2>
          @if (payments(); as page) {
            @for (payment of page.items; track payment.id) {
              <p class="mt-2 rounded-xl border border-(--ui-border) p-3 text-sm">
                <strong>{{ money(payment.amount) }}</strong>, {{ payment.receivedOn | coachingDate }}, {{ payment.method === 'BankTransfer' ? 'Havale' : 'Nakit' }}{{ payment.reversalOfPaymentId ? ', Düzeltme' : '' }}
                @if (payment.reference) { <br><span class="break-all text-(--ui-text-muted)">{{ payment.reference }}</span> }
              </p>
            } @empty { <p class="mt-2 text-sm">Henüz ödeme kaydı yok.</p> }
            @if (page.totalCount > page.pageSize) {
              <div class="mt-3 flex items-center gap-3 text-sm">
                <button type="button" [disabled]="page.pageNumber <= 1" (click)="loadPayments(page.pageNumber - 1)">Önceki</button>
                <span>{{ page.pageNumber }}. sayfa, {{ page.totalCount }} ödeme</span>
                <button type="button" [disabled]="page.pageNumber * page.pageSize >= page.totalCount" (click)="loadPayments(page.pageNumber + 1)">Sonraki</button>
              </div>
            }
          }
        </section>
      }
    </section>
  `
})
export class StudentFeeDetailComponent implements OnInit {
  private readonly api = inject(CoachingFinanceService);
  private readonly feeId = inject(ActivatedRoute).snapshot.paramMap.get('feeId') ?? '';
  readonly fee = signal<CoachingFee | null>(null);
  readonly payments = signal<CoachingPaymentPage | null>(null);
  readonly loading = signal(false);
  readonly error = signal<string | null>(null);

  async ngOnInit(): Promise<void> {
    this.loading.set(true);
    try { this.fee.set(await firstValueFrom(this.api.fee('student', '', this.feeId))); await this.loadPayments(1); }
    catch { this.error.set('Ücret bulunamadı ya da yüklenemedi.'); }
    finally { this.loading.set(false); }
  }

  async loadPayments(page: number): Promise<void> {
    try { this.payments.set(await firstValueFrom(this.api.payments('student', '', this.feeId, page))); }
    catch { this.error.set('Ödemeler yüklenemedi. Yeniden dene.'); }
  }

  money(value: number): string { return trMoney(value); }
}
