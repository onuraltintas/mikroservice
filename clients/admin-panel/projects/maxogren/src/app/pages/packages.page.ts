import { HttpClient } from '@angular/common/http';
import { ChangeDetectionStrategy, ChangeDetectorRef, Component, OnInit, inject } from '@angular/core';
import { firstValueFrom } from 'rxjs';
import { BillingHttp, MY_SUBSCRIPTION_STYLES, MY_SUBSCRIPTION_TEMPLATE, MySubscriptionController } from '../../../../../../shared/billing/my-subscription';
import { environment } from '../../environments/environment';
import { LearningSession } from '../session';

/**
 * ADR-004 L3.2: Paketlerim. maxöğren's packages and the student's own subscription, on the page every eduivme product
 * shares (clients/shared/billing): plans, documents, bank transfer, "I have paid", receipts, withdrawal.
 */
@Component({
  selector: 'mo-packages',
  standalone: true,
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `<h1>Paketlerim</h1>
    <p class="lead">Bir paket, seçtiğin sınavın ya da sınıfın bütün derslerini bir yıl boyunca açar. Öğretmenin ya da kurumun sana koltuk verdiyse ayrıca paket alman gerekmez.</p>
    ${MY_SUBSCRIPTION_TEMPLATE}`,
  styles: [`:host { display: block; --bill-accent: var(--ds-primary); --bill-on-accent: var(--ds-on-primary); --bill-surface: var(--ds-surface);
    --bill-soft: var(--ds-soft); --bill-text: var(--ds-text); --bill-muted: var(--ds-muted); --bill-border: var(--ds-field); }`, MY_SUBSCRIPTION_STYLES,
    `.bill-card { border-color: var(--ds-line); border-radius: var(--ds-radius); box-shadow: var(--ds-shadow); }`]
})
export class PackagesPage implements OnInit {
  private readonly httpClient = inject(HttpClient);
  private readonly changes = inject(ChangeDetectorRef);
  private readonly session = inject(LearningSession);
  c!: MySubscriptionController;

  ngOnInit(): void {
    const http: BillingHttp = {
      get: url => firstValueFrom(this.httpClient.get<never>(url)),
      post: (url, body) => firstValueFrom(this.httpClient.post<never>(url, body)),
      delete: url => firstValueFrom(this.httpClient.delete<never>(url)),
      blob: url => firstValueFrom(this.httpClient.get(url, { responseType: 'blob' }))
    };
    this.c = new MySubscriptionController(http, {
      product: 'learning',
      apiUrl: environment.apiUrl,
      roles: ['Student'],
      buyerName: this.session.name(),
      changed: () => this.changes.markForCheck(),
      save: (blob, fileName) => {
        const url = URL.createObjectURL(blob);
        const link = document.createElement('a');
        link.href = url; link.download = fileName; link.click();
        URL.revokeObjectURL(url);
      }
    });
    void this.c.load();
  }
}
