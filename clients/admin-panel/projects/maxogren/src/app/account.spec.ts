import { TestBed } from '@angular/core/testing';
import { provideHttpClient, withXhr } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { provideRouter, Router } from '@angular/router';
import { vi } from 'vitest';
import { AccountApi, ParentLink } from './account-api';
import { NotificationsPage } from './pages/notifications.page';
import { ParentPage } from './pages/parent.page';

// ADR-004 L2.4: Bildirimler and Velim.
describe('maxöğren hesap sayfaları', () => {
  let http: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({ providers: [provideHttpClient(withXhr()), provideHttpClientTesting(), provideRouter([])] });
    http = TestBed.inject(HttpTestingController);
  });
  afterEach(() => http.verify());

  it('lists notifications, opens one and counts it read', async () => {
    const fixture = TestBed.createComponent(NotificationsPage);
    http.expectOne(r => r.url === '/api/notifications/inbox' && r.params.get('app') === 'maxogren').flush({ unreadCount: 1, items: [
      { id: 'n1', category: 'Assignment', title: 'Yeni ödev: Kesirler', body: '8-A sınıfı', link: '/odev/a1', createdAtUtc: '2026-12-09T09:00:00Z', isRead: false }] });
    fixture.detectChanges();
    const api = TestBed.inject(AccountApi);
    expect(api.unread()).toBe(1);
    const navigate = vi.spyOn(TestBed.inject(Router), 'navigateByUrl').mockResolvedValue(true);
    (fixture.nativeElement.querySelector('.item') as HTMLButtonElement).click();
    const read = http.expectOne('/api/notifications/inbox/read');
    expect(read.request.body).toEqual({ app: 'maxogren', id: 'n1' });
    read.flush(null);
    expect(api.unread()).toBe(0);
    expect(navigate).toHaveBeenCalledWith('/odev/a1');
  });

  it('turns maxöğren off for a parent and keeps the other products as they were', () => {
    const link: ParentLink = { id: 'l1', parentName: 'Ayşe Yılmaz', relationship: 'Mother', status: 'Verified', requestedAt: '2026-12-01T00:00:00Z',
      verifiedAt: '2026-12-02T00:00:00Z', products: [
        { product: 'Coaching', studentHasAccess: false, visibleToParent: true },
        { product: 'SpeedReading', studentHasAccess: true, visibleToParent: false },
        { product: 'Learning', studentHasAccess: true, visibleToParent: true }] };
    const fixture = TestBed.createComponent(ParentPage);
    http.expectOne('/api/users/me/parent-links').flush([link]);
    fixture.detectChanges();
    const root = fixture.nativeElement as HTMLElement;
    expect(root.textContent).toContain('Ayşe Yılmaz');
    const toggle = root.querySelector('[data-testid="learning-visibility"]') as HTMLInputElement;
    expect(toggle.checked).toBe(true);
    toggle.checked = false; toggle.dispatchEvent(new Event('change'));
    const put = http.expectOne('/api/users/me/parent-links/l1/products');
    expect(put.request.body).toEqual({ coaching: true, speedReading: false, learning: false });
    put.flush(null);
    fixture.detectChanges();
    expect(root.textContent).toContain('artık görmüyor');
  });

  it('gives a one-time code with a message to share', () => {
    const fixture = TestBed.createComponent(ParentPage);
    http.expectOne('/api/users/me/parent-links').flush([]);
    fixture.detectChanges();
    (fixture.nativeElement.querySelector('[data-testid="create-code"]') as HTMLButtonElement).click();
    http.expectOne('/api/users/me/parent-link-codes').flush({ code: 'K7M2P9', expiresAt: new Date(Date.now() + 2 * 86_400_000).toISOString() });
    fixture.detectChanges();
    const root = fixture.nativeElement as HTMLElement;
    expect(root.querySelector('[data-testid="parent-code"]')?.textContent).toBe('K7M2P9');
    expect(root.querySelector('[data-testid="parent-share"]')?.textContent).toContain('https://veli.maxkoc.com/auth/register/parent, Kod: K7M2P9 (2 gün geçerli)');
  });
});
