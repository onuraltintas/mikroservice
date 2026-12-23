import { ToasterService } from '../../../core/services/toaster.service';
import { TestBed } from '@angular/core/testing';
import { HttpErrorResponse } from '@angular/common/http';
import { of, Subject, throwError } from 'rxjs';
import { CoachingFinanceComponent } from './coaching-finance.component';
import { cashRows, coachRows, receivableRows } from '../coaching-finance-export';
import { CoachingFee, CoachingFeeAccount, CoachingFinanceService } from '../../../core/services/coaching-finance.service';

const fee: CoachingFee = { id: 'fee', studentId: 'student', institutionId: 'institution', coachId: null, version: 7, title: 'Aylık koçluk', currency: 'TRY', totalAmount: 1000, paidAmount: 0, balance: 1000, overdueAmount: 500, isCancelled: false, cancellationReason: null, cancelledAt: null, installments: [{ id: 'part', sequence: 1, dueOn: '2026-10-01', amount: 1000, balance: 1000, isOverdue: true }] };
const account = (manage = true, create = true): CoachingFeeAccount => ({ totalAmount: 1000, paidAmount: 0, balance: 1000, overdueAmount: 500, canManage: manage, canCreate: create, totalCount: 1, pageNumber: 1, pageSize: 25, agreements: [fee] });
const summary = { collected: [{ year: 2026, month: 11, cashTotal: 100, bankTransferTotal: 50, total: 150 }, { year: 2026, month: 12, cashTotal: 0, bankTransferTotal: 300, total: 300 }], collectedTotal: 450,
  expected: [{ year: 2026, month: 12, amount: 200, installmentCount: 2 }], expectedLater: 75, overdueAmount: 40 };
describe('CoachingFinanceComponent', () => {
  let api: { account: ReturnType<typeof vi.fn>; payments: ReturnType<typeof vi.fn>; create: ReturnType<typeof vi.fn>; pay: ReturnType<typeof vi.fn>; reverse: ReturnType<typeof vi.fn>; cancel: ReturnType<typeof vi.fn>; cash: ReturnType<typeof vi.fn>; receivables: ReturnType<typeof vi.fn>; summary: ReturnType<typeof vi.fn>; students: ReturnType<typeof vi.fn>; coaches: ReturnType<typeof vi.fn> };
  beforeEach(() => {
    api = { account: vi.fn(() => of(account())), payments: vi.fn(() => of({ items: [], totalCount: 0, pageNumber: 1, pageSize: 25 })), create: vi.fn(() => of(fee)), pay: vi.fn(() => of({ ...fee, version: 8 })), reverse: vi.fn(() => of(fee)), cancel: vi.fn(() => of(fee)), cash: vi.fn(() => of({ items: [], totalCount: 0, pageNumber: 1, pageSize: 25, cashTotal: 0, bankTransferTotal: 0 })), receivables: vi.fn(() => of({ items: [], totalCount: 0, pageNumber: 1, pageSize: 25, balance: 0, overdueAmount: 0 })), summary: vi.fn(() => of(summary)), students: vi.fn(() => of([])), coaches: vi.fn(() => of([])) };
    TestBed.configureTestingModule({ imports: [CoachingFinanceComponent], providers: [{ provide: CoachingFinanceService, useValue: api }] });
  });
  async function setup(mode: 'staff' | 'student' | 'admin' = 'staff') {
    const fixture = TestBed.createComponent(CoachingFinanceComponent);
    fixture.componentRef.setInput('mode', mode); fixture.componentRef.setInput('studentId', 'student'); fixture.detectChanges(); await fixture.whenStable();fixture.detectChanges();fixture.detectChanges();
    return fixture;
  }
  it('loads the authenticated learner account when opened directly as a route without inputs', async () => {
    const fixture = TestBed.createComponent(CoachingFinanceComponent); fixture.detectChanges(); await fixture.whenStable();fixture.detectChanges();
    expect(api.account).toHaveBeenCalledWith('student', '', 1); expect(fixture.componentInstance.account()).not.toBeNull();
  });
  for (const mode of ['student', 'admin'] as const) it(`${mode} remains readonly even when a malformed response claims write access`, async () => {
    const fixture = await setup(mode), component = fixture.componentInstance;
    expect(fixture.nativeElement.querySelector('[data-create-fee]')).toBeNull();
    expect(fixture.nativeElement.querySelector('[data-pay-fee]')).toBeNull();
    await component.openCreate(); await component.openPayment(fee);
    expect(component.form()).toBeNull(); expect(api.pay).not.toHaveBeenCalled();
  });
  it('settles historical accounts without allowing new charges', async () => {
    api.account.mockReturnValue(of(account(true, false)));
    const fixture = await setup();
    expect(fixture.nativeElement.querySelector('[data-create-fee]')).toBeNull();
    expect(fixture.nativeElement.querySelector('[data-pay-fee]')).not.toBeNull();
  });
  it('rejects overpayment and invalid cent precision before sending', async () => {
    const component = (await setup()).componentInstance; await component.openPayment(fee);
    for (const amount of [1001, 1.001, -1, 0, NaN, 0.00000001, 0.01000001]) { component.amount = amount; component.submit(); }
    expect(api.pay).not.toHaveBeenCalled(); expect(component.error()).toBeTruthy();
  });
  it('checks the complete installment schedule in cents', async () => {
    const component = (await setup()).componentInstance; await component.openCreate(); component.title = 'Paket'; component.amount = 0.3;
    component.installments = [{ dueOn: '2026-10-01', amount: 0.1 }, { dueOn: '2026-11-01', amount: 0.2 }];
    component.submit(); expect(api.create).toHaveBeenCalledOnce();
    const body = api.create.mock.calls[0][1]; expect(body.totalAmount).toBe(0.3); expect(body.installments).toHaveLength(2);
  });
  it('blocks departure while posting, unlocks on error and retries the exact same payload', async () => {
    const post = new Subject<CoachingFee>(); api.pay.mockReturnValueOnce(post);
    const component = (await setup()).componentInstance; await component.openPayment(fee); component.amount = 250; component.submit();
    expect(await component.canLeavePage()).toBe(false); expect(component.pending()).toBe(true);
    const body = api.pay.mock.calls[0][2]; post.error(new HttpErrorResponse({ status: 503 }));
    expect(component.pending()).toBe(false); expect(component.form()).toBe('payment');
    component.amount = 900; component.submit(); expect(api.pay.mock.calls[1][2]).toEqual(body);
  });
  it('preserves the form on a stale version and explicitly reloads before another attempt', async () => {
    api.pay.mockReturnValueOnce(throwError(() => new HttpErrorResponse({ status: 409 })));
    const component = (await setup()).componentInstance; await component.openPayment(fee); component.amount = 250; component.submit();
    expect(component.conflict()).toBe(true); component.submit(); expect(api.pay).toHaveBeenCalledOnce();
    api.account.mockReturnValue(of({ ...account(), agreements: [{ ...fee, version: 9 }] }));
    await component.reloadConflict(); expect(component.amount).toBe(250); component.submit();
    expect(api.pay.mock.calls[1][2].expectedVersion).toBe(9);
  });
  it('requires a reason and confirmation for reversing a receipt', async () => {
    const component = (await setup()).componentInstance;
    await component.openReverse(fee, { id: 'payment', agreementId: fee.id, studentId: 'student', recordedByUserId: 'manager', reversalOfPaymentId: null, method: 'Cash', amount: 100, receivedOn: '2026-10-01', reference: null, createdAt: '2026-10-01T00:00:00Z' });
    component.reason = ''; component.confirmed = true; component.submit();
    component.reason = 'Hatalı kayıt'; component.confirmed = false; component.submit();
    expect(api.reverse).not.toHaveBeenCalled(); component.confirmed = true; component.submit(); expect(api.reverse).toHaveBeenCalledOnce();
  });
  it('clears account and permissions after access is revoked', async () => {
    const component = (await setup()).componentInstance; await component.openPayment(fee); component.amount = 250;
    api.pay.mockReturnValue(throwError(() => new HttpErrorResponse({ status: 403 }))); component.submit();
    expect(component.account()).toBeNull(); expect(component.form()).toBeNull(); expect(component.canManage()).toBe(false);
  });
  it('cancels old reads when switching student and ignores their delayed results', async () => {
    const old = new Subject<CoachingFeeAccount>(); api.account.mockReturnValueOnce(old);
    const fixture = await setup(); fixture.componentRef.setInput('studentId', 'new-student'); fixture.detectChanges(); await fixture.whenStable();fixture.detectChanges();
    old.next({ ...account(), balance: 9999 }); expect(fixture.componentInstance.account()?.balance).toBe(1000);
    expect(api.account).toHaveBeenLastCalledWith('staff', 'new-student', 1);
  });
  it('shows DateOnly installment dates without a timezone conversion', async () => {
    const fixture = await setup(); expect(fixture.nativeElement.textContent).toContain('01.10.2026');
    expect(fixture.nativeElement.textContent).not.toContain('30.09.2026');
  });
  it('clears the previous cash account before loading another student, including failed reads', async () => {
    const fixture = TestBed.createComponent(CoachingFinanceComponent); fixture.componentRef.setInput('mode', 'staff'); fixture.componentRef.setInput('cashView', true); fixture.detectChanges(); await fixture.whenStable();fixture.detectChanges();
    const component = fixture.componentInstance;
    const receipt = { id: 'receipt', agreementId: fee.id, studentId: 'student', recordedByUserId: 'manager', reversalOfPaymentId: null, method: 'Cash' as const, amount: 100, receivedOn: '2026-10-01', reference: null, createdAt: '2026-10-01T00:00:00Z' };
    await component.openCashAccount(receipt); expect(component.account()).not.toBeNull();
    api.account.mockReturnValueOnce(throwError(() => new HttpErrorResponse({ status: 503 })));
    await component.openCashAccount({ ...receipt, studentId: 'other' }); expect(component.account()).toBeNull(); expect(component.canManage()).toBe(false);
    expect(api.account).toHaveBeenLastCalledWith('staff', 'other', 1);
  });
  it('asks once before switching from a dirty form to another cash account', async () => {
    const fixture = TestBed.createComponent(CoachingFinanceComponent); fixture.componentRef.setInput('mode', 'staff'); fixture.componentRef.setInput('cashView', true); fixture.detectChanges(); await fixture.whenStable();fixture.detectChanges();
    const component = fixture.componentInstance;
    const receipt = { id: 'receipt', agreementId: fee.id, studentId: 'student', recordedByUserId: 'manager', reversalOfPaymentId: null, method: 'Cash' as const, amount: 100, receivedOn: '2026-10-01', reference: null, createdAt: '2026-10-01T00:00:00Z' };
    await component.openCashAccount(receipt); await component.openPayment(fee);
    const confirm = vi.spyOn(TestBed.inject(ToasterService), 'confirm').mockResolvedValueOnce(true).mockResolvedValue(false);
    await component.openCashAccount({ ...receipt, studentId: 'other' }); expect(confirm).toHaveBeenCalledOnce();
    expect(component.form()).toBeNull(); expect(api.account).toHaveBeenLastCalledWith('staff', 'other', 1); confirm.mockRestore();
  });
  it('opens an unpaid historical account from the open fee list', async () => {
    api.receivables.mockReturnValue(of({ items: [fee], totalCount: 1, pageNumber: 1, pageSize: 25, balance: fee.balance, overdueAmount: fee.overdueAmount }));
    const fixture = TestBed.createComponent(CoachingFinanceComponent); fixture.componentRef.setInput('mode', 'staff'); fixture.componentRef.setInput('cashView', true); fixture.detectChanges(); await fixture.whenStable();fixture.detectChanges();
    const button = fixture.nativeElement.querySelector('[data-open-receivable="fee"]') as HTMLButtonElement;
    expect(button).not.toBeNull(); button.click(); await vi.waitFor(()=>expect(fixture.componentInstance.account()).not.toBeNull());expect(api.account).toHaveBeenLastCalledWith('staff', 'student', 1);
  });
  for (const denied of ['cash', 'receivables'] as const) it(`invalidates every parallel read after ${denied} denies access`, async () => {
    const cash = new Subject<{ items: never[]; totalCount: number; pageNumber: number; pageSize: number; cashTotal: number; bankTransferTotal: number }>();
    const receivables = new Subject<{ items: CoachingFee[]; totalCount: number; pageNumber: number; pageSize: number; balance: number; overdueAmount: number }>();
    api.cash.mockReturnValue(cash); api.receivables.mockReturnValue(receivables);
    const fixture = TestBed.createComponent(CoachingFinanceComponent); fixture.componentRef.setInput('mode', 'staff'); fixture.componentRef.setInput('cashView', true); fixture.detectChanges(); await fixture.whenStable();fixture.detectChanges();
    const component = fixture.componentInstance;
    if (denied === 'cash') { cash.error(new HttpErrorResponse({ status: 403 })); receivables.next({ items: [fee], totalCount: 1, pageNumber: 1, pageSize: 25, balance: 1000, overdueAmount: 400 }); }
    else { receivables.error(new HttpErrorResponse({ status: 403 })); cash.next({ items: [], totalCount: 0, pageNumber: 1, pageSize: 25, cashTotal: 500, bankTransferTotal: 0 }); }
    expect(component.cash()).toBeNull(); expect(component.receivables()).toBeNull(); expect(component.account()).toBeNull();
    expect(component.loading()).toBe(false); expect(component.receivablesLoading()).toBe(false); expect(component.pending()).toBe(false);
  });
  async function cashView(coachView = false) {
    const fixture = TestBed.createComponent(CoachingFinanceComponent); fixture.componentRef.setInput('coachView', coachView); fixture.componentRef.setInput('mode', 'staff'); fixture.componentRef.setInput('cashView', true); fixture.detectChanges(); await fixture.whenStable(); fixture.detectChanges();
    return fixture;
  }
  it('names the student in both lists and in the opened account', async () => {
    api.receivables.mockReturnValue(of({ items: [{ ...fee, studentName: 'Ali Kaya' }], totalCount: 1, pageNumber: 1, pageSize: 25, balance: 1000, overdueAmount: 500 }));
    const fixture = await cashView(), text = () => fixture.nativeElement.textContent as string;
    expect(text()).toContain('Ali Kaya'); (fixture.nativeElement.querySelector('[data-open-receivable="fee"]') as HTMLButtonElement).click();
    await vi.waitFor(() => expect(fixture.componentInstance.account()).not.toBeNull()); fixture.detectChanges();
    expect(text()).toContain('Ali Kaya, ücret hesabı');
  });
  it('shows the months newest first with the coming installments, and keeps the lists when the summary fails', async () => {
    const fixture = await cashView();
    const rows = [...fixture.nativeElement.querySelectorAll('[data-testid="collected-months"] tbody tr')].map(row => (row as HTMLElement).textContent);
    expect(rows[0]).toContain('Aralık 2026'); expect(rows[1]).toContain('Kasım 2026');
    expect(fixture.nativeElement.querySelector('[data-testid="expected-months"]').textContent).toContain('200,00 TL');
    api.summary.mockReturnValue(throwError(() => new HttpErrorResponse({ status: 503 })));
    fixture.componentInstance.loadSummary(); fixture.detectChanges();
    expect(fixture.nativeElement.textContent).toContain('Ödeme özeti yüklenemedi.'); expect(fixture.componentInstance.cash()).not.toBeNull();
  });
  it('exports every page, and gives no file when a page is missing', async () => {
    const receipt = (id: string) => ({ id, agreementId: fee.id, studentId: 'student', recordedByUserId: 'm', reversalOfPaymentId: null, method: 'Cash' as const, amount: 100, receivedOn: '2026-10-01', reference: null, createdAt: '', studentName: 'Ali Kaya' });
    const component = (await cashView()).componentInstance; const create = vi.spyOn(URL, 'createObjectURL').mockReturnValue('blob:x'); vi.spyOn(HTMLAnchorElement.prototype, 'click').mockImplementation(() => undefined);
    api.cash.mockImplementation((_mode: string, _from: string, _to: string, page: number) => of({ items: [receipt(`r${page}`)], totalCount: 2, pageNumber: page, pageSize: 100, cashTotal: 200, bankTransferTotal: 0 }));
    await component.exportExcel('cash'); expect(create).toHaveBeenCalledOnce(); expect(api.cash).toHaveBeenLastCalledWith('staff', component.fromDate, component.toDate, 2, 100, '', '');
    api.cash.mockReturnValue(of({ items: [], totalCount: 2, pageNumber: 1, pageSize: 100, cashTotal: 200, bankTransferTotal: 0 }));
    await component.exportExcel('cash'); expect(create).toHaveBeenCalledOnce(); expect(component.error()).toContain('Excel'); expect(component.exporting()).toBeNull();
    vi.restoreAllMocks();
  });
  it('filters each list by student and method, in the file too', async () => {
    api.students.mockReturnValue(of([{ studentId: 's1', name: 'Ali Kaya' }, { studentId: 's2', name: null }]));
    const fixture = await cashView(), component = fixture.componentInstance;
    const choose = async (testId: string, value: string) => { const select = fixture.nativeElement.querySelector(`[data-testid="${testId}"]`) as HTMLSelectElement; select.value = value; select.dispatchEvent(new Event('change')); await fixture.whenStable(); fixture.detectChanges(); };
    await choose('receivable-student', 's1'); expect(api.receivables).toHaveBeenLastCalledWith('staff', 1, 25, 's1');
    await choose('cash-student', 's2'); await choose('cash-method', 'Cash'); expect(api.cash).toHaveBeenLastCalledWith('staff', component.fromDate, component.toDate, 1, 25, 's2', 'Cash');
    vi.spyOn(URL, 'createObjectURL').mockReturnValue('blob:x'); vi.spyOn(HTMLAnchorElement.prototype, 'click').mockImplementation(() => undefined);
    await component.exportExcel('cash'); expect(api.cash).toHaveBeenLastCalledWith('staff', component.fromDate, component.toDate, 1, 100, 's2', 'Cash'); vi.restoreAllMocks();
  });
  it('asks for the coach breakdown only for an institution and names the shared rows', async () => {
    await cashView(); expect(api.coaches).not.toHaveBeenCalled();
    const rows = [{ kind: 'Coach' as const, coachId: 'c', coachName: 'Ahmet Keke', studentCount: 2, collected: 100, balance: 50, overdueAmount: 0 }, { kind: 'SeveralCoaches' as const, coachId: null, coachName: null, studentCount: 1, collected: 20.5, balance: 0, overdueAmount: 0 }];
    api.coaches.mockReturnValue(of(rows)); const fixture = await cashView(true);
    const text = fixture.nativeElement.querySelector('[data-testid="coach-rows"]').textContent; expect(text).toContain('Ahmet Keke'); expect(text).toContain('Birden fazla öğretmeni olan öğrenciler');
    fixture.componentInstance.fromDate = '2026-10-01'; fixture.componentInstance.toDate = '2026-10-31'; fixture.componentInstance.showMovements(); expect(api.coaches).toHaveBeenLastCalledWith('2026-10-01', '2026-10-31');
    expect(coachRows(rows)[2]).toEqual(['Birden fazla öğretmeni olan öğrenciler', '1', '20.50', '0.00', '0.00']);
  });
  it('writes corrections as negative amounts and only unpaid installments, earliest due first', () => {
    const cash = cashRows([{ id: 'a', agreementId: 'f', studentId: 's', recordedByUserId: 'm', reversalOfPaymentId: 'b', method: 'BankTransfer', amount: -80.5, receivedOn: '2026-10-02', reference: 'Hatalı', createdAt: '' }]);
    expect(cash[1]).toEqual(['02.10.2026', 'Adı okunamadı', '-80.50', 'Banka havalesi', 'Düzeltme', 'Hatalı']);
    const part = (sequence: number, dueOn: string, balance: number, isOverdue = false) => ({ id: dueOn, sequence, dueOn, amount: 500, balance, isOverdue });
    const open = receivableRows([{ ...fee, studentName: 'Ali Kaya', installments: [part(1, '2026-09-01', 0), part(2, '2026-12-01', 500)] }, { ...fee, studentName: 'Ece Su', installments: [part(1, '2026-10-01', 250, true)] }]);
    expect(open.slice(1).map(row => [row[0], row[1], row[5], row[6]])).toEqual([['01.10.2026', 'Ece Su', '250.00', 'Vadesi geçti'], ['01.12.2026', 'Ali Kaya', '500.00', 'Bekliyor']]);
  });
  it('cancels only an unpaid fee with an explicit reason and confirmation', async () => {
    const component = (await setup()).componentInstance; await component.openCancel({ ...fee, paidAmount: 10 }); expect(component.form()).toBeNull();
    await component.openCancel(fee); component.reason = 'Hatalı ücret'; component.confirmed = true; component.submit();
    expect(api.cancel).toHaveBeenCalledWith('student', 'fee', { expectedVersion: 7, reason: 'Hatalı ücret' }); expect(component.form()).toBeNull();
  });
  it('rejects invalid or future receipt dates before sending money', async () => {
    const component = (await setup()).componentInstance; await component.openPayment(fee); component.amount = 10;
    for (const date of ['2026-02-31', '0000-01-01', 'not-a-date', '2999-01-01']) { component.receivedOn = date; component.submit(); }
    expect(api.pay).not.toHaveBeenCalled();
  });
  it('rejects invalid installment dates, amounts and unequal sums', async () => {
    const component = (await setup()).componentInstance; await component.openCreate(); component.title = 'Paket'; component.amount = 100;
    for (const part of [{ dueOn: '2026-02-31', amount: 100 }, { dueOn: '2026-01-01', amount: -100 }, { dueOn: '2026-01-01', amount: 99 }, { dueOn: '', amount: null }]) {
      component.installments = [part]; component.submit();
    }
    expect(api.create).not.toHaveBeenCalled();
    component.installments = [{ dueOn: '2026-01-01', amount: 100 }]; component.addInstallment(); expect(component.installments).toHaveLength(2);
    component.removeInstallment(1); expect(component.installments).toHaveLength(1); component.removeInstallment(0); expect(component.installments).toHaveLength(1);
  });
  it('shows history failures and clears the account when history access is revoked', async () => {
    const component = (await setup()).componentInstance;
    api.payments.mockReturnValueOnce(throwError(() => new HttpErrorResponse({ status: 503 }))); component.loadHistory(fee);
    expect(component.historyError()).toBeTruthy(); expect(component.historyLoading()).toBe(false); expect(component.account()).not.toBeNull();
    api.payments.mockReturnValueOnce(throwError(() => new HttpErrorResponse({ status: 403 }))); component.loadHistory(fee);
    expect(component.account()).toBeNull(); expect(component.historyFee()).toBeNull(); expect(component.historyLoading()).toBe(false);
  });
  it('keeps a dirty form when departure is declined and warns before closing the browser', async () => {
    const component = (await setup()).componentInstance; await component.openCreate();
    const confirm = vi.spyOn(TestBed.inject(ToasterService), 'confirm').mockResolvedValue(false); await component.closeForm(); expect(component.form()).toBe('create');
    const event = new Event('beforeunload', { cancelable: true }); window.dispatchEvent(event as BeforeUnloadEvent); expect(event.defaultPrevented).toBe(false); confirm.mockRestore();
  });
  it('does not request cash for a learner or an invalid period', async () => {
    const component = (await setup('student')).componentInstance; await component.loadCash(); expect(api.cash).not.toHaveBeenCalled();
    const staff = (await setup('staff')).componentInstance;
    for (const dates of [['2026-10-13', '2026-10-01'], ['2024-01-01', '2026-01-01'], ['invalid', '2026-10-01']]) {
      [staff.fromDate, staff.toDate] = dates; await staff.loadCash();
    }
    expect(api.cash).not.toHaveBeenCalled(); expect(staff.error()).toBeTruthy();
  });
});

beforeEach(() => { TestBed.overrideProvider(ToasterService, {useValue:{confirm:vi.fn().mockResolvedValue(true),success:vi.fn(),error:vi.fn(),info:vi.fn(),warning:vi.fn()}}); });
