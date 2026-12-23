import { TestBed } from '@angular/core/testing';
import { HttpErrorResponse } from '@angular/common/http';
import { Subject, of, throwError } from 'rxjs';
import { ToasterService } from '../../../core/services/toaster.service';
import { CoachingExpense, CoachingExpenseService } from '../../../core/services/coaching-expense.service';
import { expenseRows, netRows } from '../coaching-expense-export';
import { CoachingExpensesComponent } from './coaching-expenses.component';

const rent: CoachingExpense = { id: 'rent', version: 3, category: 'Rent', description: 'Ofis', amount: 1000, spentOn: '2026-12-01', sequence: 1, seriesCount: 3, isCancelled: false, cancellationReason: null, cancelledAt: null, createdAt: '' };
const gone: CoachingExpense = { ...rent, id: 'gone', seriesCount: 1, category: 'Other', isCancelled: true, cancellationReason: 'Yanlış tutar' };
const page = { total: 1000, categories: [{ category: 'Rent' as const, amount: 1000 }], items: [rent, gone], totalCount: 2, pageNumber: 1, pageSize: 25 };
const net = { months: [{ year: 2026, month: 11, collected: 500, spent: 700, net: -200 }, { year: 2026, month: 12, collected: 3000, spent: 1000, net: 2000 }], collected: 3500, spent: 1700, net: 1800, planned: 2000, plannedCount: 2 };
const status = (code: number, message?: string) => throwError(() => new HttpErrorResponse({ status: code, error: message ? { message } : null }));

describe('CoachingExpensesComponent', () => {
  let api: Record<'list' | 'net' | 'create' | 'cancel', ReturnType<typeof vi.fn>>;
  const confirm = vi.fn(async () => true);
  beforeEach(() => {
    vi.useFakeTimers({ toFake: ['Date'], now: new Date('2026-12-22T22:30:00Z') }); // already the 23rd in Turkey
    confirm.mockClear();
    api = { list: vi.fn(() => of(page)), net: vi.fn(() => of(net)), create: vi.fn(() => of([rent])), cancel: vi.fn(() => of(1)) };
    TestBed.configureTestingModule({ imports: [CoachingExpensesComponent], providers: [{ provide: CoachingExpenseService, useValue: api }, { provide: ToasterService, useValue: { confirm, success: vi.fn(), error: vi.fn() } }] });
  });
  afterEach(() => vi.useRealTimers());
  async function setup() { const fixture = TestBed.createComponent(CoachingExpensesComponent); fixture.detectChanges(); await fixture.whenStable(); fixture.detectChanges(); return fixture; }
  async function filled(values: Partial<CoachingExpensesComponent> = {}) {
    const fixture = await setup(), component = fixture.componentInstance; await component.openCreate();
    Object.assign(component, { category: 'Rent', amount: 1000, spentOn: '2026-12-31', months: 3 }, values); return { fixture, component };
  }

  it('shows this month, the last months and the planned expenses apart', async () => {
    const fixture = await setup(), text = (selector: string) => fixture.nativeElement.querySelector(selector).textContent;
    expect(api.list).toHaveBeenCalledWith('2026-12-01', '2026-12-23', '', 1);
    expect(fixture.nativeElement.querySelectorAll('[data-testid="net-months"] tbody tr')).toHaveLength(2);
    expect(text('[data-testid="net-months"] tbody tr')).toContain('Aralık 2026');
    expect(fixture.nativeElement.querySelectorAll('[data-testid="net-months"] td.overdue')).toHaveLength(1);
    expect(text('[data-expense-id="gone"]')).toContain('Yanlış tutar'); expect(fixture.nativeElement.querySelector('[data-expense-id="gone"] [data-cancel-expense]')).toBeNull();
    fixture.nativeElement.querySelector('[data-testid="show-planned"]').click();
    expect(api.list).toHaveBeenLastCalledWith('2026-12-24', '2027-12-24', '', 1);
  });
  it('enters a monthly expense once and shows the month it belongs to', async () => {
    const { fixture, component } = await filled({ spentOn: '2026-10-31', months: 5 }); fixture.detectChanges();
    expect(component.lastDate()).toBe('2027-02-28'); component.save();
    expect(api.create.mock.calls[0][0]).toMatchObject({ category: 'Rent', description: null, amount: 1000, spentOn: '2026-10-31', months: 5 });
    expect(component.form()).toBeNull(); expect(component.notice()).toBe('5 aylık gider kaydedildi.');
    expect(api.list).toHaveBeenLastCalledWith('2026-10-01', '2026-10-31', '', 1); expect(api.net).toHaveBeenCalledTimes(2);
  });
  it('explains what is missing before sending', async () => {
    for (const bad of [{ category: '' as const }, { category: 'Other' as const }, { amount: null }, { amount: 0 }, { amount: 1.001 }, { spentOn: '' }, { spentOn: '2021-12-22' }, { spentOn: '2027-12-24', months: 1 }, { months: 12, spentOn: '2027-02-01' }]) {
      const { component } = await filled(bad); component.save(); expect(component.error(), JSON.stringify(bad)).toBeTruthy();
    }
    expect(api.create).not.toHaveBeenCalled();
  });
  it('sends an unanswered save again unchanged, but lets a refused one be corrected', async () => {
    const { component } = await filled(); api.create.mockReturnValueOnce(status(503)); component.save(); component.amount = 5; component.save();
    expect(api.create.mock.calls[1][0]).toEqual(api.create.mock.calls[0][0]);
    const second = (await filled()).component; api.create.mockReturnValueOnce(status(400, 'Tutarı kontrol edin.')); second.save();
    expect(second.error()).toBe('Tutarı kontrol edin.'); expect(second.retry()).toBeNull(); second.amount = 5; second.save(); expect(api.create.mock.lastCall![0].amount).toBe(5);
  });
  it('cancels only with a reason, optionally with the following months', async () => {
    const fixture = await setup(), component = fixture.componentInstance; await component.openCancel(gone); expect(component.form()).toBeNull();
    await component.openCancel(rent); component.confirmCancel(); expect(api.cancel).not.toHaveBeenCalled();
    component.reason = ' Taşındık '; component.andLater = true; api.cancel.mockReturnValueOnce(of(3)); component.confirmCancel();
    expect(api.cancel).toHaveBeenCalledWith('rent', { expectedVersion: 3, reason: 'Taşındık', andLater: true }); expect(component.notice()).toBe('3 aylık gider iptal edildi.');
    await component.openCancel(rent); component.reason = 'x'; api.cancel.mockReturnValueOnce(status(409, 'Gider kaydı değişti.')); component.confirmCancel();
    expect(component.form()).toBeNull(); expect(component.error()).toBe('Gider kaydı değişti.'); expect(api.list).toHaveBeenCalledTimes(3);
  });
  it('asks before leaving an open form and never leaves a running save', async () => {
    const { component } = await filled(); confirm.mockResolvedValueOnce(false); expect(await component.canLeavePage()).toBe(false);
    const answer = new Subject<CoachingExpense[]>(); api.create.mockReturnValueOnce(answer); component.save(); confirm.mockClear();
    expect(await component.canLeavePage()).toBe(false); expect(confirm).not.toHaveBeenCalled(); answer.next([rent]); answer.complete(); expect(await component.canLeavePage()).toBe(true);
  });
  it('refuses a range longer than a year and pages the list that is on screen', async () => {
    const component = (await setup()).componentInstance; component.fromDate = '2025-01-01'; component.loadList(); expect(component.listError()).toBeTruthy(); expect(api.list).toHaveBeenCalledTimes(1);
    component.loadList(2); expect(api.list).toHaveBeenLastCalledWith('2026-12-01', '2026-12-23', '', 2);
  });
  it('writes Excel rows that add up to the totals', () => {
    expect(expenseRows([rent, gone]).slice(1)).toEqual([['01.12.2026', 'Kira', 'Ofis', '1000.00', 'Geçerli', '', ''], ['01.12.2026', 'Diğer', 'Ofis', '0.00', 'İptal edildi', '1000.00', 'Yanlış tutar']]);
    expect(netRows(net)[1]).toEqual(['Kasım 2026', '500.00', '700.00', '-200.00']);
  });
});
