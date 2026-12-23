import { TestBed } from '@angular/core/testing';
import { provideHttpClient, withXhr } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { StaffLearningPanelComponent } from './staff-learning-panel.component';
import { canTeachLearning } from './staff-learning.service';

const encode = (value: unknown) => btoa(JSON.stringify(value)).replace(/\+/g, '-').replace(/\//g, '_').replace(/=+$/, '');
const token = (claims: Record<string, unknown>) => `${encode({ alg: 'HS256' })}.${encode(claims)}.sig`;

describe('maxöğren in the staff portal', () => {
  it('shows the assignments to staff who may teach in maxöğren', () => {
    expect(canTeachLearning(token({ permission: ['Permissions.Coaching.View', 'Permissions.Learning.Teach'] }))).toBe(true);
    expect(canTeachLearning(token({ permission: 'Permissions.Learning.Teach' }))).toBe(true);
    expect(canTeachLearning(token({ role: 'SystemAdmin' }))).toBe(true);
    expect(canTeachLearning(token({ permission: ['Permissions.Coaching.View'] }))).toBe(false);
    expect(canTeachLearning('')).toBe(false);
  });
});

// ADR-004 L3.3: seats from the teacher's maxöğren package.
describe('maxöğren seats in the staff portal', () => {
  const base = '/api/learning/v1/teacher';
  const seats = (hasSeat: boolean) => ({ required: true, owner: 'Öğretmen paketin', planName: 'maxöğren Öğretmen 10 öğrenci (1 yıl)',
    endsAt: '2027-12-01T00:00:00Z', capacity: 10, used: hasSeat ? 1 : 0, waiting: 0,
    students: [{ studentId: 's1', name: 'Ece Kaya', hasSeat, covered: hasSeat, holdsPlaceUntil: null }] });

  it('shows the package and gives a student a seat', () => {
    TestBed.configureTestingModule({ providers: [provideHttpClient(withXhr()), provideHttpClientTesting()] });
    const http = TestBed.inject(HttpTestingController);
    const fixture = TestBed.createComponent(StaffLearningPanelComponent);
    http.expectOne(`${base}/classes`).flush([{ id: 'c1', name: '8-A', code: 'ABCD2345', memberCount: 1, createdAt: '2026-12-01T00:00:00Z', archivedAt: null }]);
    http.expectOne(`${base}/seats`).flush(seats(false));
    // ADR-005 A4: the kurum's setting, read only (no button changes it).
    http.expectOne(`${base}/ai-setting`).flush({ enabled: true, institutions: [{ institutionId: 'k1', name: 'Deneme Kurs', studentTextToCloud: false, updatedAt: null }] });
    http.expectOne(`${base}/classes/c1/members`).flush([{ studentId: 's1', displayName: 'Ece Kaya', joinedAt: '2026-12-01T00:00:00Z' }]);
    http.expectOne(r => r.url === `${base}/assignments` && r.params.get('page') === '1').flush({ items: [], total: 0, page: 1, pageSize: 20 });
    fixture.detectChanges();
    const root = fixture.nativeElement as HTMLElement;
    expect(root.querySelector('[data-testid="learning-seats"]')?.textContent).toContain('0/10');
    const card = root.querySelector('[data-testid="ai-setting"]') as HTMLElement;
    expect(card.textContent).toContain('Deneme Kurs: Yalnız kendi sunucumuz');
    expect(card.querySelector('button, input, select')).toBeNull();
    const give = [...root.querySelectorAll('button')].find(b => b.textContent?.trim() === 'Koltuk ver') as HTMLButtonElement;
    give.click();
    http.expectOne(r => r.method === 'POST' && r.url === `${base}/seats/s1`).flush({ done: true, code: 'Assigned', message: 'Koltuk verildi; öğrenci maxöğren\'e girebilir.', seats: seats(true) });
    fixture.detectChanges();
    expect(root.textContent).toContain('Koltuğu var');
    expect(root.querySelector('[data-testid="learning-seats"]')?.textContent).toContain('1/10');
    http.verify();
  });
  it('lists a class\u2019s assignments a page at a time and narrows them by status and title', async () => {
    TestBed.configureTestingModule({ providers: [provideHttpClient(withXhr()), provideHttpClientTesting()] });
    const http = TestBed.inject(HttpTestingController);
    const fixture = TestBed.createComponent(StaffLearningPanelComponent);
    const c = fixture.componentInstance;
    const listed = (match: Record<string, string | null>) => http.expectOne(r => r.method === 'GET' && r.url === `${base}/assignments`
      && Object.entries(match).every(([key, value]) => r.params.get(key) === value));
    const work = (id: string) => ({ id, classId: 'c1', className: '8-A', title: 'Ödev ' + id, instructions: null, availableFrom: null, dueAt: '2026-12-20T00:00:00Z',
      allowLate: false, allMembers: true, status: 'Published', createdAt: '2026-12-01T00:00:00Z', publishedAt: '2026-12-01T00:00:00Z', items: [], recipients: 1, submitted: 0, needsGrading: 0 });
    http.expectOne(`${base}/classes`).flush([{ id: 'c1', name: '8-A', code: 'ABCD2345', memberCount: 1, createdAt: '2026-12-01T00:00:00Z', archivedAt: null }]);
    http.expectOne(`${base}/seats`).flush(seats(true));
    http.expectOne(`${base}/ai-setting`).flush({ enabled: false, institutions: [] });
    http.expectOne(`${base}/classes/c1/members`).flush([]);
    listed({ classId: 'c1', page: '1', pageSize: '20', status: null, search: null }).flush({ items: [work('1')], total: 41, page: 1, pageSize: 20 });
    fixture.detectChanges();
    expect((fixture.nativeElement as HTMLElement).textContent).toContain('1–20 / 41 kayıt, sayfa 1 / 3');

    c.loadAssignments(3); listed({ page: '3' }).flush({ items: [work('41')], total: 41, page: 3, pageSize: 20 });
    c.assignmentStatus.set('Closed'); c.setAssignmentSearch(' kesir ');
    http.expectNone(r => r.url === `${base}/assignments`);
    await new Promise(resolve => setTimeout(resolve, 350));
    listed({ page: '1', status: 'Closed', search: 'kesir' }).flush({ items: [], total: 0, page: 1, pageSize: 20 });
    fixture.detectChanges();
    expect((fixture.nativeElement as HTMLElement).textContent).toContain('Bu süzgeçlere uyan ödev yok.');
    c.clearAssignmentFilters(); listed({ page: '1', status: null, search: null }).flush({ items: [work('1')], total: 41, page: 1, pageSize: 20 });
    http.verify();
  });
});

// 11.12.2026 live test: a student who joined while the page was open showed up only after a reload.
describe('maxöğren panel refresh', () => {
  it('reads the classes, students and assignments again when the teacher comes back to the page', () => {
    const base = '/api/learning/v1/teacher';
    TestBed.configureTestingModule({ providers: [provideHttpClient(withXhr()), provideHttpClientTesting()] });
    const http = TestBed.inject(HttpTestingController);
    const fixture = TestBed.createComponent(StaffLearningPanelComponent);
    const klass = (count: number) => [{ id: 'c1', name: '8-A', code: 'ABCD2345', memberCount: count, createdAt: '2026-12-01T00:00:00Z', archivedAt: null }];
    http.expectOne(`${base}/classes`).flush(klass(0));
    http.expectOne(`${base}/seats`).flush({ required: false, owner: null, planName: null, endsAt: null, capacity: 0, used: 0, waiting: 0, students: [] });
    http.expectOne(`${base}/ai-setting`).flush({ enabled: true, institutions: [{ institutionId: 'i1', name: 'Örnek Kurum', studentTextToCloud: false }] });
    http.expectOne(`${base}/classes/c1/members`).flush([]);
    http.expectOne(r => r.url === `${base}/assignments`).flush({ items: [], total: 0, page: 1, pageSize: 20 });
    fixture.detectChanges();
    const page = (fixture.nativeElement as HTMLElement).textContent!;
    expect(page).toContain("yalnız Türkiye'deki kendi sunucumuzda"); expect(page).not.toContain('{{'); expect(page).not.toContain('yurt dışındaki');

    document.dispatchEvent(new Event('visibilitychange'));
    http.expectOne(`${base}/classes`).flush(klass(1));
    http.expectOne(`${base}/classes/c1/members`).flush([{ studentId: 's1', displayName: 'Elif Yılmaz', joinedAt: '2026-12-11T10:00:00Z' }]);
    http.expectOne(r => r.url === `${base}/assignments`).flush({ items: [], total: 0, page: 1, pageSize: 20 });
    fixture.detectChanges();
    expect(fixture.componentInstance.classes()[0].memberCount).toBe(1);
    expect(fixture.componentInstance.members().map(m => m.displayName)).toEqual(['Elif Yılmaz']);
    http.verify();
  });
});
