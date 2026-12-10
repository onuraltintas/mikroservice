import { TestBed } from '@angular/core/testing';
import { PLATFORM_ID } from '@angular/core';
import { provideRouter } from '@angular/router';
import { of } from 'rxjs';
import { InstitutionListComponent } from './institution-list';
import { InstitutionService } from '../../../core/services/institution.service';
import { IdentityService } from '../../../core/services/identity.service';
import { AuthService } from '../../../core/auth/auth.service';
import { LocationService } from '../../../core/services/location.service';

describe('InstitutionListComponent coaching navigation', () => {
  it('links the selected institution to both coaching rosters', async () => {
    await TestBed.configureTestingModule({
      imports: [InstitutionListComponent],
      providers: [provideRouter([]),
        { provide: PLATFORM_ID, useValue: 'browser' },
        { provide: InstitutionService, useValue: { getAll: () => of({ items: [{ id: 'school-1', name: 'School', isActive: true }], totalCount: 1 }) } },
        { provide: IdentityService, useValue: {} },
        { provide: AuthService, useValue: { hasPermission: () => true, userProfile: () => ({ roles: ['SystemAdmin'] }) } },
        { provide: LocationService, useValue: { getProvinces: () => of([]) } }
      ]
    }).compileComponents();
    const fixture = TestBed.createComponent(InstitutionListComponent);
    fixture.detectChanges();
    const links = Array.from(fixture.nativeElement.querySelectorAll('a')) as HTMLAnchorElement[];
    expect(links.some(link => link.getAttribute('href') === '/dashboard/coaching/students?institutionId=school-1')).toBe(true);
    expect(links.some(link => link.getAttribute('href') === '/dashboard/coaching/teachers?institutionId=school-1')).toBe(true);
  });

  it('says which required fields are missing instead of doing nothing', async () => {
    const create = vi.fn(() => of({}));
    await TestBed.configureTestingModule({
      imports: [InstitutionListComponent],
      providers: [provideRouter([]),
        { provide: PLATFORM_ID, useValue: 'browser' },
        { provide: InstitutionService, useValue: { getAll: () => of({ items: [], totalCount: 0 }), create } },
        { provide: IdentityService, useValue: {} },
        { provide: AuthService, useValue: { hasPermission: () => true, userProfile: () => ({ roles: ['SystemAdmin'] }) } },
        { provide: LocationService, useValue: { getProvinces: () => of([{ id: 'p66', name: 'Yozgat' }]), getDistricts: () => of([{ id: 'd1', name: 'Sorgun' }]) } }
      ]
    }).compileComponents();
    const fixture = TestBed.createComponent(InstitutionListComponent);
    const c = fixture.componentInstance;
    c.showCreate.set(true);
    fixture.detectChanges();
    const page = fixture.nativeElement as HTMLElement;
    expect([...page.querySelectorAll('form[aria-label="Yeni kurum"] label')].map(label => label.firstChild?.textContent?.trim()))
      .toEqual(['Kurum adı (zorunlu)', 'Tür', 'İl (zorunlu)', 'İlçe (zorunlu)', 'E-posta (isteğe bağlı)']);

    c.draft.name = 'Deneme';
    c.create();
    fixture.detectChanges();
    expect(page.querySelector('[data-testid="create-missing"]')?.textContent).toContain('Kaydetmek için ili ve ilçeyi girin.');
    c.draft.name = ' ';
    c.create();
    expect(c.missingText()).toBe('kurum adını, ili ve ilçeyi');
    expect(create).not.toHaveBeenCalled();

    c.draft = { ...c.draft, name: 'Deneme', provinceId: 'p66', districtId: 'd1' };
    c.create();
    fixture.detectChanges();
    expect(create).toHaveBeenCalledTimes(1);
    expect(page.querySelector('[data-testid="create-missing"]')).toBeNull();
  });
});
