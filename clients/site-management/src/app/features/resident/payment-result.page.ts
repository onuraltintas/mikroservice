import { Component, OnDestroy, OnInit, inject, input, signal, ChangeDetectionStrategy } from '@angular/core';
import { RouterLink } from '@angular/router';
import { LucideDynamicIcon } from '@lucide/angular';
import { ApiService } from '../../core/api.service';
import { CardStatus, PaymentIntentStatus } from '../../core/models';
import { MoneyPipe } from '../../ui/pipes';

@Component({
  selector: 'app-payment-result',
  imports: [RouterLink, LucideDynamicIcon, MoneyPipe],
  changeDetection: ChangeDetectionStrategy.Eager,
  template: `
    <div class="max-w-md mx-auto page">
      <div class="card card-pad text-center stack items-center">
        @if (!status() || status()!.status === 1) {
          <span class="icon-tile m-payment" style="width:4rem;height:4rem;border-radius:20px"><svg lucideIcon="refresh-cw" class="animate-spin"></svg></span>
          <h1>Ödemeniz kontrol ediliyor</h1><p class="muted">Bankanın onayını bekliyoruz; birkaç saniye sürebilir.</p>
        } @else if (status()!.status === 2) {
          <span class="icon-tile m-finance" style="width:4.5rem;height:4.5rem;border-radius:22px;animation:pop var(--d-slow) var(--ease)"><svg lucideIcon="circle-check"></svg></span>
          <h1>Ödemeniz alındı</h1>
          <p class="font-display num text-3xl font-extrabold">{{ status()!.totalMinorUnits | money }}</p>
          @if (status()!.receiptNumber) { <p class="muted">Makbuz no: <strong>{{ status()!.receiptNumber }}</strong></p> }
          <a routerLink="/panel/odemeler" class="btn btn-primary">Ödemelerime dön</a>
        } @else {
          <span class="icon-tile m-ticket" style="width:4rem;height:4rem;border-radius:20px"><svg lucideIcon="circle-x"></svg></span>
          <h1>Ödeme tamamlanamadı</h1><p class="muted">{{ status()!.failureReason ?? 'Kartınızdan para çekilmedi. Tekrar deneyebilirsiniz.' }}</p>
          <a routerLink="/panel/odemeler" class="btn btn-primary">Tekrar dene</a>
        }
      </div>
    </div>
  `
})
export class PaymentResultPage implements OnInit, OnDestroy {
  private readonly api = inject(ApiService);
  readonly odeme = input<string>('');
  readonly status = signal<CardStatus | null>(null);
  private timer: ReturnType<typeof setTimeout> | null = null;
  private tries = 0;

  ngOnInit(): void { this.poll(); }
  ngOnDestroy(): void { if (this.timer) clearTimeout(this.timer); }

  private poll(): void {
    if (!this.odeme()) { this.status.set({ intentId: '', status: PaymentIntentStatus.Failed, totalMinorUnits: 0, failureReason: 'Ödeme bilgisi bulunamadı.' }); return; }
    this.api.cardStatus(this.odeme()).subscribe({
      next: s => { this.status.set(s); if (s.status === PaymentIntentStatus.Pending && ++this.tries < 15) this.timer = setTimeout(() => this.poll(), 2000); },
      error: () => { if (++this.tries < 5) this.timer = setTimeout(() => this.poll(), 2000); }
    });
  }
}
