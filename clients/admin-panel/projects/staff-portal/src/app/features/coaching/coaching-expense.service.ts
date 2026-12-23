import { HttpClient, HttpParams } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable, map } from 'rxjs';
import { environment } from '../../../environments/environment';

export type CoachingExpenseCategory = 'Rent' | 'Bills' | 'Materials' | 'Transport' | 'Staff' | 'TaxAndAccounting' | 'Advertising' | 'Software' | 'Other';
export interface CoachingExpense {
  id: string; version: number; category: CoachingExpenseCategory; description: string | null; amount: number; spentOn: string;
  sequence: number; seriesCount: number; isCancelled: boolean; cancellationReason: string | null; cancelledAt: string | null; createdAt: string;
}
/** Cancelled records are listed but not counted in the totals. */
export interface CoachingExpenseList {
  total: number; categories: { category: CoachingExpenseCategory; amount: number }[]; items: CoachingExpense[]; totalCount: number; pageNumber: number; pageSize: number;
}
export interface CoachingNetMonth { year: number; month: number; collected: number; spent: number; net: number }
/** The last twelve months up to today; `planned` is what is dated later. */
export interface CoachingNetIncome { months: CoachingNetMonth[]; collected: number; spent: number; net: number; planned: number; plannedCount: number }
export interface CoachingExpenseInput { requestId: string; category: CoachingExpenseCategory; description: string | null; amount: number; spentOn: string; months: number }
interface ApiResult<T> { success: boolean; data: T }

@Injectable({ providedIn: 'root' })
export class CoachingExpenseService {
  private readonly http = inject(HttpClient);
  private readonly root = `${environment.apiUrl}/coaching/finance/expenses`;

  list(fromDate: string, toDate: string, category: CoachingExpenseCategory | '' = '', pageNumber = 1, pageSize = 25): Observable<CoachingExpenseList> {
    let params = new HttpParams().set('fromDate', fromDate).set('toDate', toDate).set('pageNumber', pageNumber).set('pageSize', pageSize);
    if (category) params = params.set('category', category);
    return this.http.get<ApiResult<CoachingExpenseList>>(this.root, { params }).pipe(map(result => result.data));
  }
  net(): Observable<CoachingNetIncome> { return this.http.get<ApiResult<CoachingNetIncome>>(`${this.root}/net`).pipe(map(result => result.data)); }
  create(input: CoachingExpenseInput): Observable<CoachingExpense[]> { return this.http.post<ApiResult<CoachingExpense[]>>(this.root, input).pipe(map(result => result.data)); }
  cancel(id: string, input: { expectedVersion: number; reason: string; andLater: boolean }): Observable<number> {
    return this.http.post<ApiResult<{ cancelled: number }>>(`${this.root}/${encodeURIComponent(id)}/cancel`, input).pipe(map(result => result.data.cancelled));
  }
}
