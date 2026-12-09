import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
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
    TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting()] });
    const http = TestBed.inject(HttpTestingController);
    const fixture = TestBed.createComponent(StaffLearningPanelComponent);
    http.expectOne(`${base}/classes`).flush([{ id: 'c1', name: '8-A', code: 'ABCD2345', memberCount: 1, createdAt: '2026-12-01T00:00:00Z', archivedAt: null }]);
    http.expectOne(`${base}/seats`).flush(seats(false));
    // ADR-005 A4: the kurum's setting, read only (no button changes it).
    http.expectOne(`${base}/ai-setting`).flush({ enabled: true, institutions: [{ institutionId: 'k1', name: 'Deneme Kurs', studentTextToCloud: false, updatedAt: null }] });
    http.expectOne(`${base}/classes/c1/members`).flush([{ studentId: 's1', displayName: 'Ece Kaya', joinedAt: '2026-12-01T00:00:00Z' }]);
    http.expectOne(r => r.url === `${base}/assignments`).flush([]);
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
});
