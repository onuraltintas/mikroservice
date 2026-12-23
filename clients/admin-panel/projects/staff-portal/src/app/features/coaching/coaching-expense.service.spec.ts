import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { CoachingExpenseInput, CoachingExpenseService } from './coaching-expense.service';

describe('CoachingExpenseService', () => {
  beforeEach(() => TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting()] }));
  afterEach(() => TestBed.inject(HttpTestingController).verify());
  it('reads and writes the signed-in account without sending an owner', () => {
    const service = TestBed.inject(CoachingExpenseService), http = TestBed.inject(HttpTestingController), root = '/api/coaching/finance/expenses';
    service.list('2026-12-01', '2026-12-23').subscribe();
    http.expectOne(`${root}?fromDate=2026-12-01&toDate=2026-12-23&pageNumber=1&pageSize=25`).flush({ success: true, data: {} });
    service.list('2026-12-01', '2026-12-23', 'Rent', 2, 100).subscribe();
    http.expectOne(`${root}?fromDate=2026-12-01&toDate=2026-12-23&pageNumber=2&pageSize=100&category=Rent`).flush({ success: true, data: {} });
    service.net().subscribe(); http.expectOne(`${root}/net`).flush({ success: true, data: {} });
    const input: CoachingExpenseInput = { requestId: 'id', category: 'Rent', description: null, amount: 5, spentOn: '2026-12-01', months: 2 };
    service.create(input).subscribe(); const post = http.expectOne(root); expect(post.request.body).toEqual(input); post.flush({ success: true, data: [] });
    service.cancel('x', { expectedVersion: 1, reason: 'Hatalı', andLater: true }).subscribe(count => expect(count).toBe(3));
    http.expectOne(`${root}/x/cancel`).flush({ success: true, data: { cancelled: 3 } });
  });
});
