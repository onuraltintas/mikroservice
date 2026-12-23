import { provideHttpClient, withXhr } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { By } from '@angular/platform-browser';
import { throwError } from 'rxjs';
import { vi } from 'vitest';
import { COACHING_INSTITUTION_SECTIONS, COACHING_TEACHER_SECTIONS } from '../../navigation/staff-location.service';
import { StaffNotificationCenterComponent } from '../../notifications/staff-notification-center.component';
import { CoachingInstitutionAnnouncementsComponent } from './coaching-institution-announcements.component';
import { CoachingInstitutionMessagesComponent } from './coaching-institution-messages.component';
import { CoachingBulkMessageComponent } from '../../../../../../shared/coaching-bulk-message.component';
import { CoachingMessagesComponent } from '../../../../../../shared/coaching-messages.component';
import { CoachingInstitutionWorkspaceComponent } from './coaching-institution-workspace.component';
import { CoachingInstitutionService } from './coaching-institution.service';
import { CoachingTeacherWorkspaceComponent } from './coaching-teacher-workspace.component';

// Roadmap O3: teachers write to students and parents; the institution reviews a conversation with a recorded reason.
describe('O3 staff messages', () => {
  it('gives teachers a Messages section that a notification opens', async () => {
    expect(COACHING_TEACHER_SECTIONS).toContain('messages');
    TestBed.configureTestingModule({ providers: [provideHttpClient(withXhr()), provideHttpClientTesting()] });
    const workspace = TestBed.runInInjectionContext(() => new CoachingTeacherWorkspaceComponent());
    expect(workspace.sectionGroups.flatMap(group => group.items).some(item => item.value === 'messages' && item.label === 'Mesajlar')).toBe(true);
    expect(await workspace.openMessageFromNotification('c1')).toBe(true);
    expect(workspace.activeSection()).toBe('messages'); expect(workspace.notificationAssignmentId()).toBe('c1');
    workspace.rememberConversation('c2');
    expect(workspace.notificationAssignmentId()).toBe('c2');
  });

  it('opens a message notification from the notification centre', () => {
    const opened = vi.fn();
    const center = { openCoachingWeekly: { emit: vi.fn() }, openCoachingAssignment: { emit: vi.fn() }, openCoachingMessage: { emit: opened } };
    StaffNotificationCenterComponent.prototype.openTarget.call(center as unknown as StaffNotificationCenterComponent, { kind: 'message', id: 'c1', label: 'Mesajı aç' });
    expect(opened).toHaveBeenCalledWith('c1');
  });

  it('is a section of the institution workspace', () => {
    expect(COACHING_INSTITUTION_SECTIONS).toContain('messages');
    TestBed.configureTestingModule({ providers: [{ provide: CoachingInstitutionService, useValue: {} }] });
    const workspace = TestBed.runInInjectionContext(() => new CoachingInstitutionWorkspaceComponent());
    expect(workspace.sectionGroups.flatMap(group => group.items).some(item => item.value === 'messages' && item.label === 'Yazışmalar')).toBe(true);
  });

  // User decision 17.12.2026: the institution's inbox with the parents, and announcements to all of them.
  it('opens a parent\'s message from its notice in the institution workspace', async () => {
    TestBed.configureTestingModule({ providers: [provideHttpClient(withXhr()), provideHttpClientTesting(),
      { provide: CoachingInstitutionService, useValue: { getMessageBranch: () => throwError(() => new Error('offline')) } }] });
    const workspace = TestBed.runInInjectionContext(() => new CoachingInstitutionWorkspaceComponent());
    const labels = workspace.sectionGroups.flatMap(group => group.items).map(item => item.label);
    expect(labels).toEqual(expect.arrayContaining(['Veli mesajları', 'Duyurular']));
    expect(COACHING_INSTITUTION_SECTIONS).toEqual(expect.arrayContaining(['parent-messages', 'announcements']));
    expect(await workspace.openMessageFromNotification('c1')).toBe(true);
    expect(workspace.activeSection()).toBe('parent-messages'); expect(workspace.parentConversationId()).toBe('c1');

    const id = '11111111-1111-4111-8111-111111111111';
    const target = (teacher: boolean, institution: boolean, type = 'CoachingInstitutionMessage') => StaffNotificationCenterComponent.prototype.target.call(
      { product: 'coaching', canOpenCoachingAssignments: teacher, canOpenInstitutionMessages: institution } as unknown as StaffNotificationCenterComponent,
      { type, relatedEntityId: id } as never);
    expect(target(false, true)).toEqual({ kind: 'message', id, label: 'Mesajı aç' });
    expect(target(true, false)).toBeNull();
    expect(target(false, true, 'CoachingMessage')).toBeNull();
  });

  it('writes for the institution in its own inbox and names each admin', async () => {
    TestBed.configureTestingModule({ imports: [CoachingMessagesComponent], providers: [provideHttpClient(withXhr()), provideHttpClientTesting()] });
    const fixture = TestBed.createComponent(CoachingMessagesComponent); const http = TestBed.inject(HttpTestingController);
    fixture.componentRef.setInput('apiUrl', '/api'); fixture.componentRef.setInput('viewerRole', 'Institution'); fixture.componentRef.setInput('pollMs', 0);
    fixture.detectChanges();
    const item = { id: 'c1', kind: 'InstitutionParent', studentId: 's1', studentName: 'Ada Yılmaz', otherUserId: 'p1', otherName: 'Ayşe Yılmaz', otherRole: 'Parent',
      lastMessageAt: '2026-12-17T09:00:00Z', lastMessagePreview: 'Merhaba', unreadCount: 0, canSend: true };
    http.expectOne(r => r.url === '/api/coaching/institution/parent-messages/conversations').flush({ items: [item], totalCount: 1, pageNumber: 1, pageSize: 50 });
    const opening = fixture.componentInstance.open('c1');
    http.expectOne('/api/coaching/institution/parent-messages/conversations/c1').flush({ conversation: item, hasOlder: false, lastInstitutionReviewAt: null,
      messages: [{ id: 'm1', senderUserId: 'a2', senderName: 'İkinci Yönetici', mine: true, body: 'Bekliyoruz.', sentAt: '2026-12-17T09:00:00Z', readByOther: false, attachments: [] }] });
    await opening; fixture.detectChanges();
    const text = (fixture.nativeElement as HTMLElement).textContent ?? '';
    expect(text).toContain('İkinci Yönetici'); expect(text).toContain('Ada Yılmaz velisi');
  });

  it('writes to several parents chosen by grade and one by one', async () => {
    TestBed.configureTestingModule({ imports: [CoachingMessagesComponent], providers: [provideHttpClient(withXhr()), provideHttpClientTesting()] });
    const fixture = TestBed.createComponent(CoachingMessagesComponent); const http = TestBed.inject(HttpTestingController); const root = fixture.nativeElement as HTMLElement;
    fixture.componentRef.setInput('apiUrl', '/api'); fixture.componentRef.setInput('viewerRole', 'Teacher'); fixture.componentRef.setInput('pollMs', 0);
    fixture.detectChanges();
    const list = () => http.expectOne(r => r.url === '/api/coaching/messages/conversations').flush({ items: [], totalCount: 0, pageNumber: 1, pageSize: 50 });
    list(); (root.querySelector('[data-testid="bulk-message"]') as HTMLButtonElement).click(); fixture.detectChanges();
    const contact = (userId: string, name: string, studentId: string, studentName: string, gradeLevel: number | null, role = 'Parent') =>
      ({ userId, name, role, studentId, studentName, conversationId: null, educationStatus: gradeLevel ? 'Student' : 'HighSchoolGraduate', gradeLevel });
    http.expectOne('/api/coaching/messages/contacts').flush([contact('p1', 'Ayşe', 's1', 'Ada', 8), contact('p1', 'Ayşe', 's2', 'Can', 10), contact('p2', 'Ali', 's1', 'Ada', 8),
      contact('p3', 'Ece', 's3', 'Işıl', null), contact('s1', 'Ada', 's1', 'Ada', 8, 'Student')]);
    const bulk = fixture.debugElement.query(By.directive(CoachingBulkMessageComponent)).componentInstance as CoachingBulkMessageComponent;
    await vi.waitFor(() => expect(bulk.loading()).toBe(false)); fixture.detectChanges();
    expect(bulk.groups().map(x => [x.label, x.count])).toEqual([['8. sınıf', 2], ['10. sınıf', 1], ['Lise mezunu', 1]]);

    (root.querySelector('.grades input') as HTMLInputElement).click(); fixture.detectChanges();
    bulk.toggle(bulk.parents()[1]); bulk.search.set('ışıl'); fixture.detectChanges();
    expect(bulk.visible().map(x => x.userId)).toEqual(['p3']);
    expect(bulk.recipients()).toEqual([{ parentId: 'p1', studentId: 's1' }, { parentId: 'p2', studentId: 's1' }]);
    expect(root.textContent).toContain('2 veli seçildi.'); expect(root.textContent).toContain('bir kez gider');

    const confirm = vi.fn(async () => true); (bulk as unknown as { toaster: { confirm: typeof confirm } }).toaster = { confirm };
    expect(bulk.canSend()).toBe(false); bulk.body = ' Cuma toplantı ';
    const post = async () => { let request!: ReturnType<typeof http.expectOne>; await vi.waitFor(() => { request = http.expectOne('/api/coaching/messages/bulk'); }); return request; };
    let sending = bulk.send(); const first = await post(); first.flush({}, { status: 504, statusText: 'Timeout' }); await sending;
    expect(bulk.error()).toContain('iki kez gitmez');
    sending = bulk.send(); const second = await post(); expect(second.request.body).toEqual(first.request.body); expect(second.request.body.body).toBe('Cuma toplantı');
    second.flush({ sentCount: 1, skippedCount: 1 }); await sending; fixture.detectChanges();
    expect(root.textContent).toContain('Mesaj 1 veliye gönderildi. 1 veliye gönderilemedi');
    ([...root.querySelectorAll('button')].find(x => x.textContent?.includes('Yazışmalara dön')) as HTMLButtonElement).click(); fixture.detectChanges();
    list(); expect(root.querySelector('edu-coaching-bulk-message')).toBeNull();
  });

  it('sends an announcement once, also when the answer was lost', async () => {
    TestBed.configureTestingModule({ imports: [CoachingInstitutionAnnouncementsComponent], providers: [provideHttpClient(withXhr()), provideHttpClientTesting()] });
    const fixture = TestBed.createComponent(CoachingInstitutionAnnouncementsComponent); const http = TestBed.inject(HttpTestingController);
    const component = fixture.componentInstance; const confirm = vi.fn(async () => true);
    (component as unknown as { toaster: { confirm: typeof confirm } }).toaster = { confirm };
    fixture.detectChanges();
    const list = (items: unknown[]) => http.expectOne(r => r.method === 'GET' && r.url.endsWith('/coaching/institution/announcements')).flush({ items, totalCount: items.length, pageNumber: 1, pageSize: 20 });
    list([]); http.expectOne(r => r.url.endsWith('/announcements/audience')).flush({ parentCount: 12 });
    await vi.waitFor(() => expect(component.loading()).toBe(false));
    expect(component.canPublish()).toBe(false); expect(await component.canLeavePage()).toBe(true);
    component.title = ' Veli toplantısı '; component.body = 'Cuma 18.00';

    const post = async () => { let request!: ReturnType<typeof http.expectOne>;
      await vi.waitFor(() => { request = http.expectOne(r => r.method === 'POST' && r.url.endsWith('/coaching/institution/announcements')); }); return request; };
    let publishing = component.publish(); const first = await post();
    expect(confirm).toHaveBeenCalledWith(expect.stringContaining('12 veliye'));
    first.flush({}, { status: 502, statusText: 'Bad Gateway' }); await publishing;
    expect(component.error()).toContain('doğrulanamadı'); expect(component.title).toContain('Veli toplantısı');

    publishing = component.publish(); const second = await post();
    expect(second.request.body).toEqual(first.request.body); expect(second.request.body.title).toBe('Veli toplantısı');
    const sent = { id: second.request.body.id, title: 'Veli toplantısı', body: 'Cuma 18.00', sentAt: '2026-12-17T09:00:00Z', sentByName: 'Kurum Yönetici', recipientCount: 12, readCount: 3 };
    second.flush(sent); await vi.waitFor(() => list([sent])); await publishing; fixture.detectChanges();
    expect(component.title).toBe(''); const text = (fixture.nativeElement as HTMLElement).textContent ?? '';
    expect(text).toContain('Duyuru 12 veliye gönderildi.'); expect(text).toContain('12 veliden 3 kişi okudu');

    confirm.mockResolvedValue(false); component.title = 'Başka'; component.body = 'Metin';
    await component.publish(); http.expectNone(r => r.method === 'POST');
    expect(await component.canLeavePage()).toBe(false);
  });

  it('lists conversations without their text and reads one only with a reason', async () => {
    TestBed.configureTestingModule({ imports: [CoachingInstitutionMessagesComponent], providers: [provideHttpClient(withXhr()), provideHttpClientTesting()] });
    const fixture = TestBed.createComponent(CoachingInstitutionMessagesComponent); const http = TestBed.inject(HttpTestingController);
    fixture.detectChanges();
    const item = { id: 'c1', kind: 'TeacherParent', teacherId: 't1', teacherName: 'Can Öğretmen', studentId: 's1', studentName: 'Ada Yılmaz',
      counterpartId: 'p1', counterpartName: 'Ayşe Yılmaz', lastMessageAt: '2026-11-02T09:00:00Z', messageCount: 3, lastReviewedAt: null } as const;
    http.expectOne(r => r.url.endsWith('/coaching/institution/messages')).flush({ items: [item], totalCount: 1, pageNumber: 1, pageSize: 20 });
    await vi.waitFor(() => expect(fixture.componentInstance.page().items).toHaveLength(1));
    fixture.detectChanges();
    const text = () => (fixture.nativeElement as HTMLElement).textContent ?? '';
    expect(text()).toContain('Can Öğretmen'); expect(text()).toContain('Ayşe Yılmaz');

    const component = fixture.componentInstance;
    component.choose({ ...item }); component.reason = 'kısa';
    await component.open();
    http.expectNone(r => r.url.endsWith('/review'));
    component.reason = 'Veli şikâyeti üzerine inceleme';
    const opening = component.open();
    const review = http.expectOne(r => r.url.endsWith('/coaching/institution/messages/c1/review'));
    expect(review.request.body).toEqual({ reason: 'Veli şikâyeti üzerine inceleme' });
    review.flush({ conversation: {}, hasOlder: false, lastInstitutionReviewAt: '2026-11-03T08:00:00Z',
      messages: [{ id: 'm1', senderUserId: 't1', senderName: 'Can Öğretmen', mine: false, body: 'Ada çok iyi çalıştı.', sentAt: '2026-11-02T09:00:00Z', readByOther: false, attachments: [] }] });
    await opening; fixture.detectChanges();
    expect(text()).toContain('Ada çok iyi çalıştı.');
  });
});
