import { HttpClient, HttpParams } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';

export interface PropertyFinanceSummary {
  totalCashAndBankMinorUnits: number;
  totalAssessedMinorUnits: number;
  totalCollectedMinorUnits: number;
  totalExpenseMinorUnits: number;
  totalOverdueMinorUnits: number;
  documentedExpenseCount: number;
  undocumentedExpenseCount: number;
  collectionRatePercent: number;
}

export interface ExpenseListItem {
  id: string;
  financialAccountId: string;
  category: string;
  title: string;
  vendorName?: string | null;
  amountMinorUnits: number;
  expenseDate: string;
  hasDocument: boolean;
  noDocumentReason?: string | null;
  createdAtUtc: string;
}

export interface BankStatementLinePreview {
  lineId: string;
  transactionDate: string;
  direction: number; // 1 = IncomingCredit, 2 = OutgoingDebit
  amountMinorUnits: number;
  description: string;
  counterpartyName?: string | null;
  counterpartyIban?: string | null;
  matchStatus: number;
  suggestedUnitId?: string | null;
  suggestedUnitLabel?: string | null;
  suggestedExpenseCategory?: string | null;
}

@Injectable({ providedIn: 'root' })
export class SiteFinanceApiService {
  private readonly http = inject(HttpClient);
  private base(propertyId: string): string {
    return `/api/site-management/v1/properties/${propertyId}`;
  }

  getSummary(propertyId: string): Observable<PropertyFinanceSummary> {
    return this.http.get<PropertyFinanceSummary>(`${this.base(propertyId)}/finance/summary`);
  }

  getExpenses(propertyId: string, hasDocument?: boolean | null): Observable<ExpenseListItem[]> {
    let params = new HttpParams();
    if (hasDocument !== null && hasDocument !== undefined) {
      params = params.set('hasDocument', String(hasDocument));
    }
    return this.http.get<ExpenseListItem[]>(`${this.base(propertyId)}/expenses`, { params });
  }

  recordExpense(propertyId: string, payload: {
    financialAccountId: string;
    category: string;
    title: string;
    vendorName?: string;
    amountMinorUnits: number;
    expenseDate: string;
    hasDocument: boolean;
    noDocumentReason?: string;
  }): Observable<ExpenseListItem> {
    return this.http.post<ExpenseListItem>(`${this.base(propertyId)}/expenses`, payload);
  }

  recordManualPayment(propertyId: string, payload: {
    unitId: string;
    financialAccountId: string;
    paymentMethod: number;
    amountMinorUnits: number;
    paymentDate: string;
    description: string;
  }): Observable<{ ledgerEntryId: string }> {
    return this.http.post<{ ledgerEntryId: string }>(`${this.base(propertyId)}/payments/manual`, payload);
  }

  importBankStatement(propertyId: string, payload: {
    financialAccountId: string;
    sourceFileName: string;
    csvContent: string;
  }): Observable<{ importId: string; importedLineCount: number; skippedDuplicateCount: number; lines: BankStatementLinePreview[] }> {
    return this.http.post<{ importId: string; importedLineCount: number; skippedDuplicateCount: number; lines: BankStatementLinePreview[] }>(
      `${this.base(propertyId)}/bank-statements/import`, payload
    );
  }

  updateExpense(propertyId: string, expenseId: string, payload: {
    category: string;
    title: string;
    amountMinorUnits: number;
    expenseDate: string;
    hasDocument: boolean;
    reason: string;
  }): Observable<ExpenseListItem> {
    return this.http.put<ExpenseListItem>(`${this.base(propertyId)}/expenses/${expenseId}`, payload);
  }

  deleteExpense(propertyId: string, expenseId: string, reason: string): Observable<void> {
    return this.http.delete<void>(`${this.base(propertyId)}/expenses/${expenseId}`, {
      params: new HttpParams().set('reason', reason)
    });
  }

  uploadExpenseAttachment(propertyId: string, expenseId: string, file: File): Observable<{ attachmentId: string; fileName: string }> {
    const form = new FormData();
    form.append('file', file, file.name);
    return this.http.post<{ attachmentId: string; fileName: string }>(
      `${this.base(propertyId)}/expenses/${expenseId}/attachments`,
      form
    );
  }
}
