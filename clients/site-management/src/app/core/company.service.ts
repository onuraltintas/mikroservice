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

  /** "0505 707 20 05", "505 707 20 05", "+90 505 707 20 05" and "0090…" all become tel:+905057072005. */
  tel(phone?: string | null): string { const n = trNumber(phone); return n ? 'tel:+' + n : ''; }

  /** wa.me wants digits only, with the country code. */
  whatsApp(value?: string | null): string { const n = trNumber(value); return n ? 'https://wa.me/' + n : ''; }
}

/** A Turkish number as digits with the 90 country code; other international numbers (+44…) keep their own code. */
export function trNumber(value?: string | null): string {
  if (!value) return '';
  const international = /^\s*(\+|00)/.test(value);
  let d = value.replace(/\D/g, '');
  if (!d) return '';
  if (international) return d.startsWith('00') ? d.slice(2) : d;
  if (d.startsWith('90') && d.length === 12) return d;
  return '90' + d.replace(/^0+/, '');
}
