import { HttpClient, HttpParams } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';
import * as M from './models';
import { SessionService } from './session.service';

const BASE = '/api/site-management/v1';
const INBOX = '/api/notifications/inbox';
const INBOX_APP = 'site-takip';

type Query = Record<string, string | number | boolean | null | undefined>;

function params(q?: Query): HttpParams {
  let p = new HttpParams();
  for (const [k, v] of Object.entries(q ?? {})) if (v !== null && v !== undefined && v !== '') p = p.set(k, String(v));
  return p;
}

/** Every call of the site-management API used by the web app. Property calls use the active site. */
@Injectable({ providedIn: 'root' })
export class ApiService {
  private readonly http = inject(HttpClient);
  private readonly session = inject(SessionService);

  private p(path: string, propertyId?: string): string {
    const id = propertyId ?? this.session.propertyId();
    if (!id) throw new Error('No active site');
    return `${BASE}/properties/${id}${path}`;
  }

  /** A URL for a file download through the authenticated client (used with download()). */
  fileUrl(path: string, q?: Query): string {
    const qs = params(q).toString();
    return this.p(path) + (qs ? `?${qs}` : '');
  }

  download(url: string): Observable<Blob> { return this.http.get(url, { responseType: 'blob' }); }

  // ---- Public ----
  company(): Observable<M.CompanyProfile> { return this.http.get<M.CompanyProfile>(`${BASE}/public/company`); }
  sendInquiry(body: { fullName: string; email: string; phoneNumber?: string | null; propertyName?: string | null; estimatedUnitCount?: number | null; message: string; captchaToken?: string | null; website?: string | null }) {
    return this.http.post(`${BASE}/cms/inquiries`, body);
  }

  // ---- Me ----
  // The inbox lives in the shared notification service (28.11.2026); this product's key is "site-takip".
  inbox(): Observable<M.Inbox> { return this.http.get<M.Inbox>(`${INBOX}`, { params: { app: INBOX_APP } }); }
  markRead(id: string | null) { return this.http.post<void>(`${INBOX}/read`, { app: INBOX_APP, id }); }
  preferences(): Observable<M.NotificationPreferences> { return this.http.get<M.NotificationPreferences>(`${BASE}/me/notification-preferences`); }
  savePreferences(body: M.NotificationPreferences) { return this.http.put<M.NotificationPreferences>(`${BASE}/me/notification-preferences`, body); }

  onboardingState(): Observable<{ activeMemberships: { propertyId: string; propertyName: string; joinCode: string; role: number }[]; pendingJoinRequests: M.JoinRequest[] }> {
    return this.http.get<{ activeMemberships: { propertyId: string; propertyName: string; joinCode: string; role: number }[]; pendingJoinRequests: M.JoinRequest[] }>(`${BASE}/me/onboarding-state`);
  }

  // ---- Site ----
  setup(body: unknown): Observable<M.Structure> { return this.http.post<M.Structure>(`${BASE}/properties/setup`, body); }
  structure(): Observable<M.Structure> { return this.http.get<M.Structure>(`${BASE}/properties/${this.session.propertyId()}/structure`); }
  addBlock(body: { name: string; floorCount: number }) { return this.http.post(`${BASE}/properties/${this.session.propertyId()}/blocks`, body); }
  addUnit(body: unknown) { return this.http.post<M.Unit>(`${BASE}/properties/${this.session.propertyId()}/units`, body); }
  /** 18.12.2026: a tenant moves out and nobody moves in. */
  endOccupancy(occupancyId: string, body: { lastDay: string; acknowledgeOpenDebt: boolean }) {
    return this.http.post(`${BASE}/properties/${this.session.propertyId()}/occupancies/${occupancyId}/end`, body);
  }
  transferOccupancy(unitId: string, body: unknown) { return this.http.post(`${BASE}/properties/${this.session.propertyId()}/units/${unitId}/transfer`, body); }
  /** 07.12.2026: removes a unit, resident record or empty block that nothing refers to yet (409 with a reason otherwise). */
  /** 14.12.2026: corrects a unit's block, number, floor, type, area or land share. */
  updateUnit(unitId: string, body: { blockId: string; unitNumber: string; floorNumber: number; unitType: number; areaSquareMeters: number; landShareRatio: number }) {
    return this.http.put<M.Unit>(`${BASE}/properties/${this.session.propertyId()}/units/${unitId}`, body);
  }
  deleteUnit(unitId: string) { return this.http.delete(`${BASE}/properties/${this.session.propertyId()}/units/${unitId}`); }
  deleteOccupancy(occupancyId: string) { return this.http.delete(`${BASE}/properties/${this.session.propertyId()}/occupancies/${occupancyId}`); }
  updateOccupancy(occupancyId: string, body: { fullName: string; phoneNumber: string | null; email: string | null; noContact?: boolean | null }) {
    return this.http.put<M.Occupancy>(`${BASE}/properties/${this.session.propertyId()}/occupancies/${occupancyId}`, body);
  }
  deleteBlock(blockId: string) { return this.http.delete(`${BASE}/properties/${this.session.propertyId()}/blocks/${blockId}`); }
  /** 07.12.2026: the unit-and-resident list as an Excel file (or CSV), filled in from the template. */
  importUnitsFile(file: File) {
    const form = new FormData(); form.append('file', file, file.name);
    return this.http.post<M.UnitImportResult>(`${BASE}/properties/${this.session.propertyId()}/units/import`, form);
  }
  importTemplateUrl(): string { return this.p('/units/import-template'); }
  /** 07.12.2026: every export is Excel. */
  unitsXlsxUrl(): string { return this.p('/units/export'); }
  ledgerXlsxUrl(q: M.LedgerQuery): string { return this.fileUrl('/reports/ledger/xlsx', q as Query); }
  expensesXlsxUrl(q: { from?: string; to?: string; hasDocument?: boolean; category?: string }): string { return this.fileUrl('/reports/expenses/xlsx', q); }
  importUnitsCsv(csvContent: string) { return this.http.post<{ createdBlocks: number; createdUnits: number; createdOccupancies: number; skippedDuplicates: number; warnings: string[] }>(`${BASE}/properties/${this.session.propertyId()}/units/bulk-import-csv`, { csvContent }); }
  plan(): Observable<M.PlanInfo> { return this.http.get<M.PlanInfo>(this.p('/plan')); }
  financeSummary(): Observable<M.FinanceSummary> { return this.http.get<M.FinanceSummary>(this.p('/finance/summary')); }

  // ---- Charges ----
  financeSettings(): Observable<M.FinanceSettings> { return this.http.get<M.FinanceSettings>(this.p('/finance/settings')); }
  saveFinanceSettings(body: M.FinanceSettings) { return this.http.put<M.FinanceSettings>(this.p('/finance/settings'), body); }
  exemptions(): Observable<M.Exemption[]> { return this.http.get<M.Exemption[]>(this.p('/exemptions')); }
  createExemption(body: M.UpsertExemption) { return this.http.post<M.Exemption>(this.p('/exemptions'), body); }
  updateExemption(id: string, body: M.UpsertExemption) { return this.http.put<M.Exemption>(this.p(`/exemptions/${id}`), body); }
  endExemption(id: string, endDate: string) { return this.http.post<M.Exemption>(this.p(`/exemptions/${id}/end`), { endDate }); }
  moveExemption(id: string, unitId: string, date: string) { return this.http.post<M.Exemption>(this.p(`/exemptions/${id}/move`), { unitId, date }); }
  chargeTypes(): Observable<M.ChargeType[]> { return this.http.get<M.ChargeType[]>(this.p('/charge-types')); }
  deleteChargeType(id: string) { return this.http.delete<void>(this.p(`/charge-types/${id}`)); }
  saveChargeType(id: string | null, body: unknown) { return id ? this.http.put<M.ChargeType>(this.p(`/charge-types/${id}`), body) : this.http.post<M.ChargeType>(this.p('/charge-types'), body); }
  coefficients(): Observable<{ unitId: string; chargeTypeId?: string | null; coefficient: number }[]> { return this.http.get<{ unitId: string; chargeTypeId?: string | null; coefficient: number }[]>(this.p('/coefficients')); }
  saveCoefficients(body: { chargeTypeId?: string | null; units: { unitId: string; coefficient: number }[] }) { return this.http.put(this.p('/coefficients'), body); }
  previewCharges(body: M.ChargeRequest): Observable<M.ChargePreview> { return this.http.post<M.ChargePreview>(this.p('/charges/preview'), body); }
  amountFile(file: File): Observable<M.AmountFileResult> { const f = new FormData(); f.append('file', file, file.name); return this.http.post<M.AmountFileResult>(this.p('/charges/amount-file'), f); }
  unitMessages(unitId: string, skip = 0, take = 50): Observable<M.UnitMessage[]> { return this.http.get<M.UnitMessage[]>(this.p(`/units/${unitId}/messages`), { params: params({ skip, take }) }); }
  createCharges(body: M.ChargeRequest): Observable<M.ChargeBatch> { return this.http.post<M.ChargeBatch>(this.p('/charges'), body); }
  charges(q?: { unitId?: string; status?: number; period?: string; open?: boolean }): Observable<M.Charge[]> { return this.http.get<M.Charge[]>(this.p('/charges'), { params: params(q) }); }
  cancelCharge(id: string, reason: string) { return this.http.post<void>(this.p(`/charges/${id}/cancel`), { reason }); }
  batches(skip = 0, take = 30): Observable<M.ChargeBatch[]> { return this.http.get<M.ChargeBatch[]>(this.p('/charge-batches'), { params: params({ skip, take }) }); }
  /** 18.12.2026: the debts list page by page, searched and totalled on the server. */
  chargePage(q: { unitId?: string; status?: number; period?: string; open?: boolean; q?: string; skip?: number; take?: number }): Observable<M.ChargePage> {
    return this.http.get<M.ChargePage>(this.p('/charges/page'), { params: params(q) });
  }
  batchCharges(id: string): Observable<M.Charge[]> { return this.http.get<M.Charge[]>(this.p(`/charge-batches/${id}/charges`)); }
  publishBatch(id: string) { return this.http.post<M.ChargeBatch>(this.p(`/charge-batches/${id}/publish`), {}); }
  cancelBatch(id: string, reason: string) { return this.http.post<M.ChargeBatch>(this.p(`/charge-batches/${id}/cancel`), { reason }); }
  plans(): Observable<M.RecurringPlan[]> { return this.http.get<M.RecurringPlan[]>(this.p('/recurring-plans')); }
  savePlan(id: string | null, body: unknown) { return id ? this.http.put<M.RecurringPlan>(this.p(`/recurring-plans/${id}`), body) : this.http.post<M.RecurringPlan>(this.p('/recurring-plans'), body); }
  runPlans() { return this.http.post<{ plansChecked: number; batchesCreated: number; chargesCreated: number }>(this.p('/recurring-plans/run'), {}); }
  recordPayment(body: { unitId: string; financialAccountId: string; paymentMethod: number; amountMinorUnits: number; paymentDate: string; description?: string | null; chargeIds?: string[] | null }) {
    return this.http.post<M.PaymentResult>(this.p('/payments'), body);
  }
  reversePayment(entryId: string, reason: string) { return this.http.post<void>(this.p(`/payments/${entryId}/reverse`), { reason }); }
  runLateFees() { return this.http.post<{ chargesCreated: number; totalMinorUnits: number }>(this.p('/late-fees/run'), {}); }
  unitAccount(unitId: string): Observable<M.UnitAccount> { return this.http.get<M.UnitAccount>(this.p(`/units/${unitId}/account`)); }
  residents(unitId: string): Observable<M.Resident[]> { return this.http.get<M.Resident[]>(this.p(`/units/${unitId}/residents`)); }
  myCharges(): Observable<M.UnitAccount[]> { return this.http.get<M.UnitAccount[]>(this.p('/me/charges')); }
  periodLocks(): Observable<M.PeriodLock[]> { return this.http.get<M.PeriodLock[]>(this.p('/period-locks')); }
  lockPeriod(period: string) { return this.http.post<void>(this.p('/period-locks'), { period }); }
  receiptPdfUrl(entryId: string) { return this.p(`/ledger/${entryId}/receipt/pdf`); }
  /** 15.12.2026: a resident's own payments and receipts (the ledger receipt above is for management). */
  myPayments(): Observable<M.MyPayment[]> { return this.http.get<M.MyPayment[]>(this.p('/me/payments')); }
  myReceiptUrl(entryId: string) { return this.p(`/me/payments/${entryId}/receipt/pdf`); }

  // ---- Payment channels ----
  accounts(): Observable<M.Account[]> { return this.http.get<M.Account[]>(this.p('/accounts')); }
  saveAccount(id: string | null, body: unknown) { return id ? this.http.put<M.Account>(this.p(`/accounts/${id}`), body) : this.http.post<M.Account>(this.p('/accounts'), body); }
  paymentInfo(): Observable<M.PaymentInfo> { return this.http.get<M.PaymentInfo>(this.p('/payment-info')); }
  notices(status?: number, skip?: number, take?: number): Observable<M.PaymentNotice[]> { return this.http.get<M.PaymentNotice[]>(this.p('/payment-notices'), { params: params({ status, skip, take }) }); }
  createNotice(body: { unitId: string; financialAccountId: string; amountMinorUnits: number; transferDate: string; senderName: string; note?: string | null; chargeIds?: string[] | null }) {
    return this.http.post<M.PaymentNotice>(this.p('/payment-notices'), body);
  }
  uploadNoticeReceipt(id: string, file: File) { const f = new FormData(); f.append('file', file); return this.http.post<void>(this.p(`/payment-notices/${id}/receipt`), f); }
  noticeReceiptUrl(id: string) { return this.p(`/payment-notices/${id}/receipt`); }
  approveNotice(id: string) { return this.http.post<M.PaymentNotice>(this.p(`/payment-notices/${id}/approve`), {}); }
  rejectNotice(id: string, reason: string) { return this.http.post<M.PaymentNotice>(this.p(`/payment-notices/${id}/reject`), { reason }); }
  uploadStatement(accountId: string, file: File, notBefore?: string | null) {
    const f = new FormData(); f.append('file', file); f.append('financialAccountId', accountId);
    if (notBefore) f.append('notBefore', notBefore);
    return this.http.post<M.StatementImport>(this.p('/bank-statements/upload'), f);
  }
  statementImports(skip = 0, take = 30): Observable<M.StatementImportSummary[]> { return this.http.get<M.StatementImportSummary[]>(this.p('/bank-statements'), { params: params({ skip, take }) }); }
  recheckStatement(importId: string): Observable<M.StatementLine[]> { return this.http.post<M.StatementLine[]>(this.p(`/bank-statements/${importId}/recheck`), {}); }
  expenseCategories(): Observable<M.ExpenseCategory[]> { return this.http.get<M.ExpenseCategory[]>(this.p('/expense-categories')); }
  addExpenseCategory(name: string) { return this.http.post<M.ExpenseCategory>(this.p('/expense-categories'), { name }); }
  updateExpenseCategory(name: string, change: { newName?: string; isHidden?: boolean }) { return this.http.put<void>(this.p('/expense-categories'), { name, ...change }); }
  deleteExpenseCategory(name: string) { return this.http.delete<void>(this.p('/expense-categories'), { params: { name } }); }
  statementStatus(accountId: string): Observable<M.StatementStatus> {
    return this.http.get<M.StatementStatus>(this.p('/bank-statements/status'), { params: { financialAccountId: accountId } });
  }
  statementLines(importId: string): Observable<M.StatementLine[]> { return this.http.get<M.StatementLine[]>(this.p(`/bank-statements/${importId}/lines`)); }
  applyStatement(importId: string, decisions: M.StatementDecision[]) { return this.http.post<{ payments: number; expenses: number; linkedToNotices: number; ignored: number; rulesSaved: number }>(this.p(`/bank-statements/${importId}/apply`), { decisions }); }
  cardSettings(): Observable<M.CardSettings> { return this.http.get<M.CardSettings>(this.p('/card-settings')); }
  saveCardSettings(body: unknown) { return this.http.put<M.CardSettings>(this.p('/card-settings'), body); }
  startCard(unitId: string, chargeIds: string[] | null) { return this.http.post<M.CardStart>(this.p('/payments/card/start'), { unitId, chargeIds }); }
  cardStatus(intentId: string, propertyId?: string) { return this.http.get<M.CardStatus>(this.p(`/payments/card/${intentId}`, propertyId)); }

  // ---- Expenses ----
  expenses(q?: { hasDocument?: boolean; category?: string; from?: string; to?: string }): Observable<M.Expense[]> { return this.http.get<M.Expense[]>(this.p('/expenses'), { params: params(q) }); }
  recordExpense(body: unknown) { return this.http.post<M.Expense>(this.p('/expenses'), body); }
  markExpenseDocument(id: string) { return this.http.post<void>(this.p(`/expenses/${id}/attach-document`), {}); }
  changeExpenseCategory(id: string, category: string) { return this.http.put<void>(this.p(`/expenses/${id}/category`), { category }); }
  reverseEntry(entryId: string, reason: string) { return this.http.post<void>(this.p(`/ledger/${entryId}/reverse`), { reason }); }
  /** 16.12.2026: title, payee and note of an expense; amount, date and account stay. */
  updateExpenseDetails(id: string, body: { title: string; vendorName: string | null; noDocumentReason: string | null }) { return this.http.put<M.Expense>(this.p(`/expenses/${id}/details`), body); }

  // ---- Unit balances and advances (16.12.2026) ----
  balances(): Observable<M.UnitBalance[]> { return this.http.get<M.UnitBalance[]>(this.p('/balances')); }
  balancesXlsxUrl(): string { return this.fileUrl('/balances/xlsx'); }
  /** 16.12.2026: people with open charges; one Excel per person, or all of them in a zip. */
  debtors(): Observable<M.Debtor[]> { return this.http.get<M.Debtor[]>(this.p('/debtors')); }
  debtorXlsxUrl(key: string): string { return this.p(`/debtors/${key}/xlsx`); }
  debtorsZipUrl(): string { return this.p('/debtors/zip'); }
  unitPayments(unitId: string): Observable<M.UnitPayment[]> { return this.http.get<M.UnitPayment[]>(this.p(`/units/${unitId}/payments`)); }
  applyCredit(unitId: string) { return this.http.post<{ appliedMinorUnits: number; creditMinorUnits: number }>(this.p(`/units/${unitId}/credit/apply`), {}); }
  refundCredit(unitId: string, body: { financialAccountId: string; amountMinorUnits: number; date: string; description: string | null }) {
    return this.http.post<{ chargeId: string; expenseId: string }>(this.p(`/units/${unitId}/credit/refund`), body);
  }
  reallocatePayment(entryId: string, allocations: { chargeId: string; amountMinorUnits: number }[]) {
    return this.http.post<M.UnitPayment>(this.p(`/payments/${entryId}/reallocate`), { allocations });
  }

  // ---- Payables: the site's own bills (16.12.2026) ----
  payables(status?: string, q?: string, skip?: number, take?: number): Observable<M.Payable[]> { return this.http.get<M.Payable[]>(this.p('/payables'), { params: params({ status, q, skip, take }) }); }
  payablesSummary(): Observable<M.PayablesSummary> { return this.http.get<M.PayablesSummary>(this.p('/payables/summary')); }
  createPayable(body: M.UpsertPayable) { return this.http.post<M.Payable>(this.p('/payables'), body); }
  updatePayable(id: string, body: M.UpsertPayable) { return this.http.put<M.Payable>(this.p(`/payables/${id}`), body); }
  cancelPayable(id: string, reason: string) { return this.http.post<M.Payable>(this.p(`/payables/${id}/cancel`), { reason }); }
  payPayable(id: string, body: { financialAccountId: string; amountMinorUnits: number; paidOn: string; hasDocument: boolean; noDocumentReason: string | null }) {
    return this.http.post<M.Payable>(this.p(`/payables/${id}/pay`), body);
  }
  payableCandidates(id: string): Observable<M.PayableCandidate[]> { return this.http.get<M.PayableCandidate[]>(this.p(`/payables/${id}/candidates`)); }
  linkPayableExpense(id: string, expenseId: string) { return this.http.post<M.Payable>(this.p(`/payables/${id}/link-expense`), { expenseId }); }
  scanPayable(file: File) { const f = new FormData(); f.append('file', file); return this.http.post<M.InvoiceScan>(this.p('/payables/scan'), f); }
  addPayableFile(id: string, file: File) { const f = new FormData(); f.append('file', file); return this.http.post<M.PayableFile>(this.p(`/payables/${id}/files`), f); }
  payableFileUrl(fileId: string) { return this.p(`/payables/files/${fileId}`); }

  // ---- General assembly (19.12.2026) ----
  meetings(): Observable<M.MeetingSummary[]> { return this.http.get<M.MeetingSummary[]>(this.p('/general-meetings')); }
  meeting(id: string): Observable<M.Meeting> { return this.http.get<M.Meeting>(this.p(`/general-meetings/${id}`)); }
  meetingAgendaDefaults(): Observable<string[]> { return this.http.get<string[]>(this.p('/general-meetings/agenda-defaults')); }
  createMeeting(body: M.SaveMeeting): Observable<M.Meeting> { return this.http.post<M.Meeting>(this.p('/general-meetings'), body); }
  updateMeeting(id: string, body: M.SaveMeeting): Observable<M.Meeting> { return this.http.put<M.Meeting>(this.p(`/general-meetings/${id}`), body); }
  deleteMeeting(id: string): Observable<void> { return this.http.delete<void>(this.p(`/general-meetings/${id}`)); }
  setMeetingHeld(id: string, body: { session: M.MeetingSession; chairName?: string | null; secretaryNames?: string | null }): Observable<M.Meeting> {
    return this.http.post<M.Meeting>(this.p(`/general-meetings/${id}/held`), body);
  }
  sendMeetingCall(id: string, body: M.SendMeetingCall): Observable<M.SendMeetingCallResult> { return this.http.post<M.SendMeetingCallResult>(this.p(`/general-meetings/${id}/send`), body); }
  meetingRecipients(id: string): Observable<M.MeetingRecipient[]> { return this.http.get<M.MeetingRecipient[]>(this.p(`/general-meetings/${id}/recipients`)); }
  meetingDeliveryRows(id: string): Observable<M.MeetingDeliveryRow[]> { return this.http.get<M.MeetingDeliveryRow[]>(this.p(`/general-meetings/${id}/delivery-rows`)); }
  meetingDeliveries(id: string): Observable<M.MeetingDelivery[]> { return this.http.get<M.MeetingDelivery[]>(this.p(`/general-meetings/${id}/deliveries`)); }
  saveMeetingDelivery(id: string, body: M.MeetingDelivery): Observable<M.MeetingDelivery[]> { return this.http.put<M.MeetingDelivery[]>(this.p(`/general-meetings/${id}/deliveries`), body); }
  meetingAttendance(id: string): Observable<M.MeetingAttendance> { return this.http.get<M.MeetingAttendance>(this.p(`/general-meetings/${id}/attendance`)); }
  setMeetingAttendance(id: string, items: { attendeeId: string; presence: M.Presence; proxyName?: string | null }[]): Observable<M.MeetingAttendance> {
    return this.http.put<M.MeetingAttendance>(this.p(`/general-meetings/${id}/attendance`), { items });
  }
  meetingDecisions(id: string): Observable<M.MeetingDecision[]> { return this.http.get<M.MeetingDecision[]>(this.p(`/general-meetings/${id}/decisions`)); }
  saveMeetingDecision(id: string, itemId: string, body: M.SaveDecision): Observable<M.MeetingDecision[]> {
    return this.http.put<M.MeetingDecision[]>(this.p(`/general-meetings/${id}/decisions/${itemId}`), body);
  }
  publishMeeting(id: string): Observable<M.Meeting> { return this.http.post<M.Meeting>(this.p(`/general-meetings/${id}/publish`), {}); }
  meetingPdfUrl(id: string, kind: M.MeetingPdf, unitId?: string): string { return this.fileUrl(`/general-meetings/${id}/pdf/${kind}`, { unitId }); }
  // 21.12.2026: the legislation page.
  legislationList(): Observable<M.LegislationSummary[]> { return this.http.get<M.LegislationSummary[]>(this.p('/legislation')); }
  legislation(id: string): Observable<M.LegislationDocument> { return this.http.get<M.LegislationDocument>(this.p(`/legislation/${id}`)); }
  residentMeeting(id: string): Observable<M.ResidentMeeting> { return this.http.get<M.ResidentMeeting>(this.p(`/general-meetings/${id}/resident`)); }
  residentMeetingPdfUrl(id: string, kind: 'call' | 'minutes'): string { return this.fileUrl(`/general-meetings/${id}/resident/pdf/${kind}`); }
  publicMeetingCall(token: string): Observable<M.PublicMeetingCall> { return this.http.get<M.PublicMeetingCall>(`${BASE}/public/meeting-call/${encodeURIComponent(token)}`); }
  publicMeetingCallPdfUrl(token: string): string { return `${BASE}/public/meeting-call/${encodeURIComponent(token)}/pdf`; }
  recurringPayables(): Observable<M.RecurringPayable[]> { return this.http.get<M.RecurringPayable[]>(this.p('/recurring-payables')); }
  saveRecurringPayable(id: string | null, body: M.UpsertRecurringPayable) {
    return id ? this.http.put<M.RecurringPayable>(this.p(`/recurring-payables/${id}`), body) : this.http.post<M.RecurringPayable>(this.p('/recurring-payables'), body);
  }

  // ---- Notifications (site) ----
  notificationSettings(): Observable<M.NotificationSettings> { return this.http.get<M.NotificationSettings>(this.p('/notification-settings')); }
  saveNotificationSettings(body: M.NotificationSettings) { return this.http.put<M.NotificationSettings>(this.p('/notification-settings'), body); }
  broadcasts(skip = 0, take = 30): Observable<M.Broadcast[]> { return this.http.get<M.Broadcast[]>(this.p('/broadcasts'), { params: params({ skip, take }) }); }
  previewBroadcast(target: number, targetIds: string[] | null) { return this.http.post<M.RecipientPreview>(this.p('/broadcasts/preview'), { target, targetIds }); }
  sendBroadcast(body: { target: number; targetIds: string[] | null; title: string; body: string; push: boolean; email: boolean; sms: boolean; alsoAnnouncement: boolean; scheduledAtUtc: string | null }) {
    return this.http.post<M.Broadcast>(this.p('/broadcasts'), body);
  }
  runReminders() { return this.http.post<{ sent: number }>(this.p('/reminders/run-due-check'), {}); }
  sendDebtReminders(body: { unitIds: string[]; push: boolean; email: boolean; sms: boolean; note?: string | null }): Observable<M.DebtReminderResult> {
    return this.http.post<M.DebtReminderResult>(this.p('/debt-reminders'), body);
  }

  // ---- Community ----
  announcements(skip = 0, take = 50): Observable<M.Announcement[]> { return this.http.get<M.Announcement[]>(this.p('/announcements'), { params: params({ skip, take }) }); }
  createAnnouncement(body: { title: string; content: string; isPinned: boolean }) { return this.http.post<M.Announcement>(this.p('/announcements'), body); }
  tickets(state?: string | null, skip = 0, take = 50): Observable<M.Ticket[]> { return this.http.get<M.Ticket[]>(this.p('/tickets'), { params: params({ state, skip, take }) }); }
  createTicket(body: { unitId: string | null; category: string; title: string; description: string; hasPhotoAttachment: boolean }) { return this.http.post<M.Ticket>(this.p('/tickets'), body); }
  updateTicket(id: string, status: number, managerNote: string | null) { return this.http.patch<M.Ticket>(this.p(`/tickets/${id}/status`), { status, managerNote }); }
  /** 15.12.2026: receipts on payments and bills shown to residents. */
  uploadPaymentReceipt(entryId: string, file: File) { const f = new FormData(); f.append('file', file); return this.http.post<void>(this.p(`/payments/${entryId}/receipt-file`), f); }
  paymentReceiptUrl(entryId: string) { return this.p(`/payments/${entryId}/receipt-file`); }
  myPaymentReceiptUrl(entryId: string) { return this.p(`/me/payments/${entryId}/receipt-file`); }
  expenseAttachments(id: string): Observable<M.ExpenseFile[]> { return this.http.get<M.ExpenseFile[]>(this.p(`/expenses/${id}/attachments`)); }
  uploadExpenseAttachment(id: string, file: File) { const f = new FormData(); f.append('file', file); return this.http.post<unknown>(this.p(`/expenses/${id}/attachments`), f); }
  deleteExpenseAttachment(id: string, fileId: string) { return this.http.delete<void>(this.p(`/expenses/${id}/attachments/${fileId}`)); }
  expenseAttachmentUrl(fileId: string) { return this.p(`/attachments/${fileId}`); }
  shareExpense(id: string, share: boolean) { return this.http.put<void>(this.p(`/expenses/${id}/share`), { share }); }
  sharedInvoices(): Observable<M.SharedInvoice[]> { return this.http.get<M.SharedInvoice[]>(this.p('/shared-invoices')); }
  sharedInvoiceFileUrl(expenseId: string, fileId: string) { return this.p(`/shared-invoices/${expenseId}/files/${fileId}`); }
  /** 15.12.2026: the gate, parcels, bookings and maintenance (Faz 5). */
  visitorPasses(scope?: string, skip = 0, take = 50): Observable<M.VisitorPass[]> { return this.http.get<M.VisitorPass[]>(this.p('/visitors/passes'), { params: params({ scope, skip, take }) }); }
  createVisitorPass(body: { unitId: string; visitorName: string; vehiclePlate: string | null; validFromUtc: string; validUntilUtc: string }) { return this.http.post<M.VisitorPass>(this.p('/visitors/passes'), body); }
  checkInPass(id: string) { return this.http.post<{ message: string }>(this.p(`/visitors/passes/${id}/check-in`), {}); }
  checkInCode(qrToken: string) { return this.http.post<{ message: string }>(this.p('/visitors/check-in'), { qrToken }); }
  revokePass(id: string) { return this.http.post<void>(this.p(`/visitors/passes/${id}/revoke`), {}); }
  parcels(status?: number, skip = 0, take = 50): Observable<M.Parcel[]> { return this.http.get<M.Parcel[]>(this.p('/parcels'), { params: params({ status, skip, take }) }); }
  createParcel(body: { unitId: string; carrierName: string; trackingCode: string | null }) { return this.http.post<M.Parcel>(this.p('/parcels'), body); }
  deliverParcel(id: string) { return this.http.post<M.Parcel>(this.p(`/parcels/${id}/deliver`), {}); }
  facilities(): Observable<M.Facility[]> { return this.http.get<M.Facility[]>(this.p('/facilities')); }
  createFacility(name: string) { return this.http.post<M.Facility>(this.p('/facilities'), { name, maxConcurrentCapacity: 1 }); }
  reservations(facilityId?: string): Observable<M.Reservation[]> { return this.http.get<M.Reservation[]>(this.p('/facilities/reservations'), { params: facilityId ? { facilityId } : {} }); }
  reserve(body: { facilityId: string; unitId: string; startsAtUtc: string; endsAtUtc: string }) { return this.http.post<M.Reservation>(this.p('/facilities/reservations'), body); }
  cancelReservation(id: string) { return this.http.post<void>(this.p(`/facilities/reservations/${id}/cancel`), {}); }
  maintenance(): Observable<M.MaintenanceItem[]> { return this.http.get<M.MaintenanceItem[]>(this.p('/maintenance/schedules')); }
  createMaintenance(body: { assetName: string; vendorName: string | null; intervalDays: number; nextDueDate: string }) { return this.http.post<M.MaintenanceItem>(this.p('/maintenance/schedules'), body); }
  completeMaintenance(id: string) { return this.http.post<M.MaintenanceItem>(this.p(`/maintenance/schedules/${id}/complete`), { completedDate: null }); }
  /** 15.12.2026: a request's messages and photos. */
  ticketThread(id: string): Observable<M.TicketThread> { return this.http.get<M.TicketThread>(this.p(`/tickets/${id}/thread`)); }
  ticketComment(id: string, body: string) { return this.http.post<M.TicketComment>(this.p(`/tickets/${id}/comments`), { body }); }
  uploadTicketPhoto(id: string, file: File) { const f = new FormData(); f.append('file', file); return this.http.post<{ id: string }>(this.p(`/tickets/${id}/photos`), f); }
  ticketPhotoUrl(id: string, photoId: string) { return this.p(`/tickets/${id}/photos/${photoId}`); }

  // ---- Members ----
  members(): Observable<{ members: M.Member[]; pendingInvitations: M.Invitation[] }> { return this.http.get<{ members: M.Member[]; pendingInvitations: M.Invitation[] }>(this.p('/members')); }
  invite(body: { email: string; role: number; unitId: string | null; validDays: number }) { return this.http.post<M.Invitation>(this.p('/invitations'), body); }
  removeMember(membershipId: string) { return this.http.delete<void>(this.p(`/members/${membershipId}`)); }
  joinRequests(): Observable<M.JoinRequest[]> { return this.http.get<M.JoinRequest[]>(this.p('/join-requests')); }
  reviewJoinRequest(id: string, approve: boolean, assignedUnitId: string | null, rejectionReason: string | null) {
    return this.http.post<M.JoinRequest>(this.p(`/join-requests/${id}/review`), { approve, assignedUnitId, rejectionReason });
  }

  // ---- Reports ----
  incomeExpense(from?: string, to?: string): Observable<M.IncomeExpense> { return this.http.get<M.IncomeExpense>(this.p('/reports/income-expense'), { params: params({ from, to }) }); }
  trialBalance(from?: string, to?: string): Observable<M.TrialBalance> { return this.http.get<M.TrialBalance>(this.p('/reports/trial-balance'), { params: params({ from, to }) }); }
  budgetActual(year: number): Observable<M.BudgetActual> { return this.http.get<M.BudgetActual>(this.p('/reports/budget-actual'), { params: params({ year }) }); }
  ledger(q: M.LedgerQuery): Observable<M.LedgerRow[]> {
    return this.http.get<M.LedgerRow[]>(this.p('/reports/ledger'), { params: params(q as Query) });
  }
  /** 18.12.2026: the ledger page by page with the count and total of every matching row. */
  ledgerPage(q: M.LedgerQuery & { skip?: number; take?: number }): Observable<M.LedgerPage> {
    return this.http.get<M.LedgerPage>(this.p('/reports/ledger/page'), { params: params(q as Query) });
  }
  aging(): Observable<M.AgingRow[]> { return this.http.get<M.AgingRow[]>(this.p('/reports/unit-balances')); }
  budget(year: number): Observable<{ year: number; lines: M.BudgetLine[] }> { return this.http.get<{ year: number; lines: M.BudgetLine[] }>(this.p(`/budgets/${year}`)); }
  saveBudget(year: number, lines: M.BudgetLine[]) { return this.http.put<{ year: number; lines: M.BudgetLine[] }>(this.p(`/budgets/${year}`), { lines }); }
}
