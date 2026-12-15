import { Injectable, inject, signal } from '@angular/core';
import { firstValueFrom } from 'rxjs';
import { ApiService } from '../../core/api.service';
import { money, todayIso } from '../../core/format';
import { Account, AccountType, PaymentMethod } from '../../core/models';
import { errorText } from '../../core/session.service';
import { ToastService } from '../../core/toast.service';
import { ConfirmService } from '../../ui/confirm.service';

export interface QuickCollectTarget {
  id: string;
  label: string;
  balance?: number;
}

/** Picks the first active Bank account, falling back to the first active account. */
export function defaultPaymentAccount(accounts: Account[]): Account | undefined {
  const active = accounts.filter(a => a.isActive);
  return active.find(a => a.accountType === AccountType.Bank) ?? active[0];
}

/** One-click full-balance collection via bank transfer with confirmation and receipt toast. */
@Injectable({ providedIn: 'root' })
export class QuickCollectService {
  private readonly api = inject(ApiService);
  private readonly confirm = inject(ConfirmService);
  private readonly toast = inject(ToastService);

  /** Unit id currently being processed, used to disable duplicate clicks. */
  readonly busy = signal<string | null>(null);

  async collect(target: QuickCollectTarget, cachedAccounts?: Account[]): Promise<boolean> {
    if (this.busy()) return false;
    this.busy.set(target.id);
    try {
      const [account, accounts] = await Promise.all([
        firstValueFrom(this.api.unitAccount(target.id)),
        cachedAccounts?.length ? Promise.resolve(cachedAccounts) : firstValueFrom(this.api.accounts())
      ]);

      const amount = account.openMinorUnits - account.creditMinorUnits;
      if (amount <= 0) {
        this.toast.info('Açık borç yok.');
        return false;
      }

      const dest = defaultPaymentAccount(accounts);
      if (!dest) {
        this.toast.error('Hesap seçin (Site ayarları → Hesaplar).');
        return false;
      }

      const { ok } = await this.confirm.ask({
        title: 'Tamamını tahsil et',
        text: `${target.label} · ${money(amount)} havale olarak ${dest.name} hesabına işlensin mi? Makbuz kesilir.`,
        confirmText: 'Tahsil et'
      });
      if (!ok) return false;

      const res = await firstValueFrom(this.api.recordPayment({
        unitId: target.id,
        financialAccountId: dest.id,
        paymentMethod: PaymentMethod.BankTransfer,
        amountMinorUnits: amount,
        paymentDate: todayIso(),
        description: 'Tahsilat'
      }));

      this.toast.success(res.receiptNumber ? `Tahsilat kaydedildi · makbuz ${res.receiptNumber}` : 'Tahsilat kaydedildi.');
      return true;
    } catch (e) {
      this.toast.error(errorText(e));
      return false;
    } finally {
      this.busy.set(null);
    }
  }
}
