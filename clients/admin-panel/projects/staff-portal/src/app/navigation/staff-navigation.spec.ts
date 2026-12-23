import { Location } from '@angular/common';
import { provideLocationMocks, SpyLocation } from '@angular/common/testing';
import { ChangeDetectorRef, DestroyRef, EnvironmentInjector, createEnvironmentInjector, signal } from '@angular/core';
import { provideHttpClient, withXhr } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { vi } from 'vitest';
import { ToasterService } from '../../../../../src/app/core/services/toaster.service';
import { StaffAuthService } from '../auth/staff-auth.service';
import { StaffProductAccess } from '../auth/staff-auth.models';
import { AppComponent } from '../app.component';
import { CoachingTeacherWorkspaceComponent } from '../features/coaching/coaching-teacher-workspace.component';
import { CoachingInstitutionWorkspaceComponent } from '../features/coaching/coaching-institution-workspace.component';
import { CoachingInstitutionService } from '../features/coaching/coaching-institution.service';
import { formatStaffPath, labelTableCells, parseStaffPath, StaffLocationService } from './staff-location.service';
import { StaffSectionMenuComponent, StaffSectionMenuService } from './staff-section-menu.component';

// Roadmap O2: the staff portal has addresses, groups its sections and works on the phone.
beforeEach(() => TestBed.overrideProvider(ToasterService, { useValue: { confirm: vi.fn().mockResolvedValue(true), success: vi.fn(), error: vi.fn(), info: vi.fn(), warning: vi.fn() } }));
const assignmentId = '3f2b8a52-6c1e-4f0e-9d7a-0b6c2a1e5d44';
const studentId = '6a1f9c3e-2b7d-4e8a-9c0f-1d2e3f4a5b6c';
const decisionId = '9b8c7d6e-5f4a-4b3c-8d2e-1f0a9b8c7d6e';

describe('O2 staff addresses', () => {
  it('reads and writes product, workspace, section and the item being looked at', () => {
    expect(parseStaffPath(`/coaching/teacher/assignments/${assignmentId}`)).toEqual({ product: 'coaching', role: 'teacher', section: 'assignments', id: assignmentId, week: null });
    expect(parseStaffPath(`/coaching/teacher/tracking/${studentId}/2026-10-26/${decisionId}?x=1`)).toEqual({ product: 'coaching', role: 'teacher', section: 'tracking', id: null,
      week: { studentId, weekStart: '2026-10-26', decisionId } });
    expect(parseStaffPath('/coaching/institution/teachers')).toEqual({ product: 'coaching', role: 'institution', section: 'teachers', id: null, week: null });
    expect(parseStaffPath('/speed-reading')).toEqual({ product: 'speed-reading', role: null, section: null, id: null, week: null });
    expect(parseStaffPath('/coaching/teacher/unknown')?.section).toBeNull();
    expect(parseStaffPath('/coaching/teacher/assignments/not-an-id')?.id).toBeNull();
    expect(parseStaffPath('/coaching/teacher/tracking/' + studentId + '/2026-10-27')?.week).toBeNull();
    expect(parseStaffPath('/')).toBeNull(); expect(parseStaffPath('/elsewhere/teacher')).toBeNull();
    expect(formatStaffPath({ product: 'coaching', role: 'teacher', section: 'assignments', id: assignmentId, week: null })).toBe(`/coaching/teacher/assignments/${assignmentId}`);
    expect(formatStaffPath({ product: 'coaching', role: 'teacher', section: 'tracking', id: null, week: { studentId, weekStart: '2026-10-26', decisionId: null } }))
      .toBe(`/coaching/teacher/tracking/${studentId}/2026-10-26`);
    expect(formatStaffPath({ product: 'coaching', role: null, section: 'goals', id: null, week: null })).toBe('/coaching');
  });
});

describe('O2 teacher workspace', () => {
  function workspace(path = '/') {
    TestBed.resetTestingModule();
    TestBed.configureTestingModule({ providers: [provideLocationMocks(), StaffLocationService] });
    const location = TestBed.inject(Location) as SpyLocation; location.replaceState(path);
    const component = TestBed.runInInjectionContext(() => new CoachingTeacherWorkspaceComponent());
    return { component, location };
  }

  it('opens on the tracking centre', () => {
    expect(workspace().component.activeSection()).toBe('tracking');
  });

  it('opens the section and assignment in the address after a refresh', () => {
    const { component } = workspace(`/coaching/teacher/assignments/${assignmentId}`);
    expect(component.activeSection()).toBe('assignments');
    expect(component.notificationAssignmentId()).toBe(assignmentId);
    const weekly = workspace(`/coaching/teacher/tracking/${studentId}/2026-10-26`).component;
    expect(weekly.notificationWeeklyTarget()).toEqual({ studentId, weekStart: '2026-10-26', decisionId: null });
  });

  it('writes each section to the address and follows the back button', async () => {
    const { component, location } = workspace();
    await component.selectSection('goals');
    expect(location.path()).toBe('/coaching/teacher/goals');
    await component.selectSection('exams');
    location.simulateUrlPop('/coaching/teacher/goals'); await vi.waitFor(() => expect(component.activeSection()).toBe('goals'));
    expect(await component.openAssignmentFromNotification(assignmentId)).toBe(true);
    expect(location.path()).toBe(`/coaching/teacher/assignments/${assignmentId}`);
  });

  it('stays put and restores the address when leaving would lose unsaved work', async () => {
    const { component, location } = workspace('/coaching/teacher/finance');
    component.financePanel = { canLeavePage: async () => false };
    location.simulateUrlPop('/coaching/teacher/students');
    await vi.waitFor(() => expect(location.path()).toBe('/coaching/teacher/finance'));
    expect(component.activeSection()).toBe('finance');
  });
});

describe('O2 institution workspace', () => {
  it('keeps its section in the address', async () => {
    TestBed.configureTestingModule({ providers: [provideLocationMocks(), StaffLocationService, { provide: CoachingInstitutionService, useValue: {} }] });
    const location = TestBed.inject(Location) as SpyLocation; location.replaceState('/coaching/institution/analytics');
    const component = TestBed.runInInjectionContext(() => new CoachingInstitutionWorkspaceComponent());
    expect(component.activeSection()).toBe('analytics');
    await component.selectSection('subscription');
    expect(location.path()).toBe('/coaching/institution/subscription');
  });
});

describe('section menu in the side menu', () => {
  function setup(ready = signal(true)) {
    TestBed.resetTestingModule();
    TestBed.configureTestingModule({ providers: [provideLocationMocks(), StaffLocationService] });
    const service = TestBed.inject(StaffSectionMenuService), active = signal('students');
    const owner = createEnvironmentInjector([], TestBed.inject(EnvironmentInjector));
    const select = vi.fn(async (value: string) => active.set(value));
    service.register({ role: 'institution', label: 'Kurum bölümleri', active, select, ready, groups: [
      { label: 'Kişiler', icon: 'user', items: [{ value: 'students', label: 'Öğrenciler', testId: 'students-tab' }, { value: 'teachers', label: 'Öğretmenler' }] },
      { label: 'Ödeme', icon: 'wallet', items: [{ value: 'finance', label: 'Tahsilat hareketleri' }] }] }, owner.get(DestroyRef));
    const fixture = TestBed.createComponent(StaffSectionMenuComponent); fixture.detectChanges();
    const picked: string[] = []; fixture.componentInstance.chosen.subscribe(value => picked.push(value));
    return { service, active, owner, fixture, picked, page: fixture.nativeElement as HTMLElement };
  }

  it('shows labelled groups of links with their own address and marks the open section', () => {
    const { page, fixture, active, service } = setup();
    expect(page.querySelector('nav')?.getAttribute('aria-label')).toBe('Kurum bölümleri');
    expect([...page.querySelectorAll('ul')].map(list => list.getAttribute('aria-label'))).toEqual(['Kişiler', 'Ödeme']);
    const links = [...page.querySelectorAll('a')];
    expect(links.map(link => link.getAttribute('href'))).toEqual(['/coaching/institution/students', '/coaching/institution/teachers', '/coaching/institution/finance']);
    expect(page.querySelector('[data-testid=students-tab]')).toBe(links[0]);
    active.set('finance'); fixture.detectChanges();
    expect(links.map(link => link.getAttribute('aria-current'))).toEqual([null, null, 'page']);
    expect(service.activeLabel()).toBe('Tahsilat hareketleri');
  });

  it('opens one group at a time, starting with the open section, and names it while its group is closed', () => {
    const { page, fixture, active } = setup();
    const toggles = [...page.querySelectorAll<HTMLButtonElement>('button')], panels = toggles.map(button => page.querySelector('#' + button.getAttribute('aria-controls'))!);
    const state = () => [toggles.map(button => button.getAttribute('aria-expanded')), panels.map(panel => panel.hasAttribute('inert'))];
    expect(state()).toEqual([['true', 'false'], [false, true]]);
    toggles[1].click(); fixture.detectChanges();
    expect(state()).toEqual([['false', 'true'], [true, false]]);
    expect(toggles[0].textContent).toContain('Öğrenciler');
    toggles[1].click(); fixture.detectChanges();
    expect(state()).toEqual([['false', 'false'], [true, true]]);
    active.set('finance'); fixture.detectChanges();
    expect(state()).toEqual([['false', 'true'], [true, false]]);
  });

  it('asks for the section on a plain click and leaves a new tab to the browser', () => {
    const { page, picked } = setup(); const link = page.querySelectorAll('a')[1];
    const plain = new MouseEvent('click', { bubbles: true, cancelable: true }); link.dispatchEvent(plain);
    expect(plain.defaultPrevented).toBe(true); expect(picked).toEqual(['teachers']);
    let prevented = true;
    page.addEventListener('click', event => { prevented = event.defaultPrevented; event.preventDefault(); }, { once: true });
    link.dispatchEvent(new MouseEvent('click', { bubbles: true, cancelable: true, ctrlKey: true }));
    expect(prevented).toBe(false); expect(picked).toEqual(['teachers']);
  });

  it('is empty until the workspace is ready and after it is gone', () => {
    const ready = signal(false); const { page, fixture, owner, service } = setup(ready);
    expect(page.querySelector('nav')).toBeNull(); expect(service.activeLabel()).toBeNull();
    ready.set(true); fixture.detectChanges(); expect(page.querySelector('nav')).not.toBeNull();
    owner.destroy(); fixture.detectChanges(); expect(page.querySelector('nav')).toBeNull();
  });

  it('keeps the menu of the workspace that opened when the previous one closes later', () => {
    const { owner, service } = setup();
    const next = createEnvironmentInjector([], TestBed.inject(EnvironmentInjector));
    service.register({ role: 'teacher', label: 'Öğretmen bölümleri', groups: [], active: () => '', select: async () => undefined }, next.get(DestroyRef));
    owner.destroy(); expect(service.menu()?.role).toBe('teacher');
  });
});

describe('O2 portal shell', () => {
  function app(path: string, roles: string[] = ['Teacher', 'InstitutionAdmin'], products: StaffProductAccess['product'][] = ['coaching']) {
    TestBed.resetTestingModule();
    TestBed.configureTestingModule({ providers: [provideLocationMocks(), StaffLocationService, { provide: StaffAuthService, useValue: {
      products: signal<StaffProductAccess[]>(products.map(product => ({ product, roles }))), activeProduct: signal(products[0]), isAuthenticated: () => true } }, { provide: ChangeDetectorRef, useValue: { markForCheck: vi.fn() } }] });
    const location = TestBed.inject(Location) as SpyLocation; location.replaceState(path);
    return { component: TestBed.runInInjectionContext(() => new AppComponent()), location };
  }

  it('starts on the product and workspace in the address', () => {
    expect(app('/speed-reading/teacher', ['Teacher'], ['speed-reading']).component.selectedProduct).toBe('speed-reading');
    expect(app('/coaching/teacher/tracking').component.activeWorkspaceRole).toBe('teacher');
    expect(app('/coaching/institution').component.activeWorkspaceRole).toBe('institution');
  });

  it('writes the workspace to the address and gives the institution workspace the phone menu too', async () => {
    const { component, location } = app('/');
    await component.selectWorkspaceRole('teacher');
    expect(location.path()).toBe('/coaching/teacher');
    await component.selectWorkspaceRole('institution');
    expect(location.path()).toBe('/coaching/institution');
    expect(component.hasPhoneMenu).toBe(true);
  });

  it('shows the welcome card only on the first section of a Koçluk workspace', () => {
    for (const path of ['/', '/coaching/teacher', '/coaching/teacher/tracking', '/coaching/institution', '/coaching/institution/overview']) expect(app(path).component.showsWelcome, path).toBe(true);
    for (const path of ['/coaching/teacher/finance', '/coaching/teacher/students', '/coaching/institution/expenses', '/coaching/institution/students']) expect(app(path).component.showsWelcome, path).toBe(false);
    expect(app('/speed-reading/teacher', ['Teacher'], ['speed-reading']).component.showsWelcome).toBe(true);
  });

  it('closes the phone menu and changes the section of the open workspace', async () => {
    const { component } = app('/coaching/teacher');
    const workspace = TestBed.runInInjectionContext(() => new CoachingTeacherWorkspaceComponent());
    component.menuOpen.set(true);
    await component.chooseSectionFromMenu('goals');
    expect(component.menuOpen()).toBe(false); expect(workspace.activeSection()).toBe('goals');
    workspace.financePanel = { canLeavePage: async () => false };
    await component.chooseSectionFromMenu('exams');
    expect(workspace.activeSection()).toBe('goals');
  });
});

describe('maxöğren page of the portal', () => {
  const token = (permission: string[]) => `x.${btoa(JSON.stringify({ permission }))}.x`;
  const owned = { required: true, planName: 'maxöğren Kurum' };
  function app(path: string, answer: object | null, permission = ['Permissions.Learning.Teach']) {
    TestBed.resetTestingModule();
    const products: StaffProductAccess[] = [{ product: 'coaching', roles: ['InstitutionAdmin'] }, { product: 'speed-reading', roles: ['Teacher'] }];
    const activeProduct = signal(products[0].product);
    TestBed.configureTestingModule({ providers: [provideHttpClient(withXhr()), provideHttpClientTesting(), provideLocationMocks(), StaffLocationService,
      { provide: StaffAuthService, useValue: { products: signal(products), activeProduct, isAuthenticated: () => true, getAccessToken: () => token(permission),
        switchProduct: async (product: StaffProductAccess['product']) => activeProduct.set(product) } },
      { provide: ChangeDetectorRef, useValue: { markForCheck: vi.fn() } }] });
    const location = TestBed.inject(Location) as SpyLocation; location.replaceState(path);
    const component = TestBed.runInInjectionContext(() => new AppComponent()), http = TestBed.inject(HttpTestingController);
    TestBed.tick();
    const asked = http.match('/api/learning/v1/teacher/seats');
    if (answer) asked[0].flush(answer); else asked[0]?.flush(null, { status: 404, statusText: 'Not Found' });
    TestBed.tick();
    return { component, location, asked };
  }

  it('is offered only to staff with a valid maxöğren package', () => {
    expect(app('/', owned).component.learningAccess()).toBe('yes');
    expect(app('/', { required: true, planName: null }).component.learningAccess()).toBe('no');
    expect(app('/', { required: false, planName: null }).component.learningAccess()).toBe('no');
    expect(app('/', null).component.learningAccess()).toBe('no');
    const other = app('/', null, ['Permissions.Coaching.View']);
    expect(other.component.learningAccess()).toBe('no'); expect(other.asked).toHaveLength(0);
  });

  it('opens at its own address, replaces the workspace and gives it back', async () => {
    const { component, location } = app('/coaching/institution/students', owned);
    component.notificationsVisible = true;
    await component.openLearning();
    expect(location.path()).toBe('/maxogren'); expect(component.learningOpen).toBe(true); expect(component.notificationsVisible).toBe(false);
    expect(component.isInstitutionWorkspaceSelected).toBe(false); expect(component.hasPhoneMenu).toBe(true); expect(component.showsWelcome).toBe(false);
    TestBed.tick(); expect(location.path()).toBe('/maxogren');
    await component.chooseProductFromMenu('coaching');
    expect(location.path()).toBe('/coaching/institution'); expect(component.isInstitutionWorkspaceSelected).toBe(true);
    await component.openLearning(); await component.chooseProductFromMenu('speed-reading');
    expect(component.learningOpen).toBe(false); expect(component.isSpeedReadingTeacherWorkspaceSelected).toBe(true); expect(location.path()).not.toBe('/maxogren');
  });

  it('stays open after a refresh, and leads to the workspace without a package', () => {
    const kept = app('/maxogren', owned); expect(kept.component.learningOpen).toBe(true); expect(kept.location.path()).toBe('/maxogren');
    const refused = app('/maxogren', { required: true, planName: null });
    expect(refused.component.learningOpen).toBe(false); expect(refused.location.path()).toBe('/coaching/institution');
  });

  it('follows the back and forward buttons and never drops unsaved work', async () => {
    const { component, location } = app('/coaching/institution/students', owned);
    await component.openLearning();
    location.simulateUrlPop('/coaching/institution/students'); await vi.waitFor(() => expect(component.learningOpen).toBe(false));
    location.simulateUrlPop('/maxogren'); await vi.waitFor(() => expect(component.learningOpen).toBe(true));
    location.simulateUrlPop('/coaching/institution/students'); await vi.waitFor(() => expect(component.learningOpen).toBe(false));
    component.coachingInstitutionWorkspace = { canLeavePage: async () => false, openMessageFromNotification: async () => false };
    await component.openLearning(); expect(component.learningOpen).toBe(false);
    const owner = createEnvironmentInjector([], TestBed.inject(EnvironmentInjector));
    TestBed.inject(StaffSectionMenuService).register({ role: 'institution', label: '', groups: [], active: () => 'students', select: async () => undefined }, owner.get(DestroyRef));
    location.simulateUrlPop('/maxogren'); await vi.waitFor(() => expect(location.path()).toBe('/coaching/institution/students'));
    expect(component.learningOpen).toBe(false);
  });

  it('closes notifications and account settings when the section changes', () => {
    const { component } = app('/coaching/institution', owned), active = signal('overview');
    const owner = createEnvironmentInjector([], TestBed.inject(EnvironmentInjector));
    TestBed.inject(StaffSectionMenuService).register({ role: 'institution', label: '', groups: [], active, select: async () => undefined }, owner.get(DestroyRef));
    TestBed.tick(); component.notificationsVisible = component.accountSettingsVisible = true;
    TestBed.tick(); expect(component.notificationsVisible).toBe(true);
    active.set('students'); TestBed.tick();
    expect([component.notificationsVisible, component.accountSettingsVisible]).toEqual([false, false]);
  });
});

describe('O2 tables on the phone', () => {
  it('labels each cell with its column so rows can be shown as cards', () => {
    const root = document.createElement('div');
    root.innerHTML = '<table><thead><tr><th>Öğrenci</th><th>Durum</th></tr></thead><tbody><tr><td>Ada</td><td data-label="Özel">Teslim</td></tr></tbody></table><table><tbody><tr><td>Başlıksız</td></tr></tbody></table>';
    labelTableCells(root);
    const cells = [...root.querySelectorAll('td')];
    expect(cells.map(cell => cell.getAttribute('data-label'))).toEqual(['Öğrenci', 'Özel', null]);
  });
});
