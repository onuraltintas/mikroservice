import { Injectable, inject, signal } from '@angular/core';
import { ApiService } from './api.service';
import { CompanyProfile } from './models';

/** The company details the system admin keeps (logo, phones, address...), loaded once. */
@Injectable({ providedIn: 'root' })
export class CompanyService {
  private readonly api = inject(ApiService);
  readonly info = signal<CompanyProfile | null>(null);
  private loaded = false;

  load(): void {
    if (this.loaded) return;
    this.loaded = true;
    this.api.company().subscribe({ next: c => this.info.set(c), error: () => (this.loaded = false) });
  }

  tel(phone?: string | null): string { return phone ? 'tel:+90' + phone.replace(/\D/g, '').replace(/^0/, '') : ''; }
}
