import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { COACHING_PORTAL_ROUTES } from '../coaching-portal.routes';
import { ParentAnnouncementsComponent } from './parent-announcements.component';
import { parentNotificationLabel, parentNotificationTarget } from './parent-model';

// User decision 17.12.2026: the announcements of the child's institution.
describe('parent announcements', () => {
  const row = (id: string, isNew = false) => ({ id, institutionName: 'Merkez Kurs', title: `Duyuru ${id}`, body: 'Cuma 18.00', sentAt: '2026-12-17T09:00:00Z', isNew });

  it('shows the announcements and loads older ones without repeating a row', () => {
    TestBed.configureTestingModule({ imports: [ParentAnnouncementsComponent], providers: [provideRouter([]), provideHttpClient(), provideHttpClientTesting()] });
    const fixture = TestBed.createComponent(ParentAnnouncementsComponent); const http = TestBed.inject(HttpTestingController); const root = fixture.nativeElement as HTMLElement;
    fixture.detectChanges();
    const page = (number: string) => http.expectOne(r => r.url.endsWith('/coaching/parents/me/announcements') && r.params.get('pageNumber') === number);
    page('1').flush({ items: [row('a', true), row('b')], totalCount: 3, pageNumber: 1, pageSize: 20 }); fixture.detectChanges();
    expect(root.textContent).toContain('Merkez Kurs'); expect(root.querySelectorAll('li.is-unread')).toHaveLength(1);
    (root.querySelector('button.cp-more') as HTMLButtonElement).click();
    page('2').flush({ items: [row('b'), row('c')], totalCount: 3, pageNumber: 2, pageSize: 20 }); fixture.detectChanges();
    expect([...root.querySelectorAll('li strong')].map(x => x.textContent)).toEqual(['Duyuru a', 'Duyuru b', 'Duyuru c']);
    expect(root.querySelector('button.cp-more')).toBeNull();
  });

  it('says so when there is none and when loading failed', () => {
    TestBed.configureTestingModule({ imports: [ParentAnnouncementsComponent], providers: [provideRouter([]), provideHttpClient(), provideHttpClientTesting()] });
    const fixture = TestBed.createComponent(ParentAnnouncementsComponent); const http = TestBed.inject(HttpTestingController); const root = fixture.nativeElement as HTMLElement;
    fixture.detectChanges();
    http.expectOne(() => true).flush({}, { status: 500, statusText: 'Error' }); fixture.detectChanges();
    expect(root.querySelector('[role=alert]')?.textContent).toContain('yüklenemedi'); expect(root.querySelector('.cp-empty')).toBeNull();
    fixture.componentInstance.load(); http.expectOne(() => true).flush({ items: [], totalCount: 0, pageNumber: 1, pageSize: 20 }); fixture.detectChanges();
    expect(root.querySelector('.cp-empty')?.textContent).toContain('Henüz duyuru yok');
  });

  it('is a page for parents that its notice opens', () => {
    expect(COACHING_PORTAL_ROUTES.find(r => r.path === 'parent/announcements')?.data?.['coachingRoles']).toEqual(['Parent']);
    expect(parentNotificationLabel('ParentAnnouncement')).toBe('Kurum duyurusu');
    expect(parentNotificationTarget({ type: 'ParentAnnouncement', relatedEntityId: null })).toEqual({ path: '/coaching-portal/parent/announcements', label: 'Duyuruyu aç' });
  });
});
