import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { ToasterService } from '../../core/services/toaster.service';
import { SiteLegacyImportComponent } from './legacy-import.component';

// 14.12.2026: the one-time move from the old program: blocks are guessed, a missing unit is listed, the real run needs a dry run.
describe('SiteLegacyImportComponent', () => {
  let http: HttpTestingController;
  const toaster = { confirm: vi.fn(async () => true), success: vi.fn(), error: vi.fn() };

  beforeEach(() => {
    TestBed.configureTestingModule({
      imports: [SiteLegacyImportComponent],
      providers: [provideHttpClient(), provideHttpClientTesting(), { provide: ToasterService, useValue: toaster }]
    });
    http = TestBed.inject(HttpTestingController);
  });

  it('maps "H" to "H Blok", lists G-0 as missing and imports only after a dry run', async () => {
    const component = TestBed.createComponent(SiteLegacyImportComponent).componentInstance;
    const picking = component.pickProperty('p1');
    http.expectOne('/api/site-management/v1/admin/properties/p1/legacy-import').flush({
      accounts: [{ id: 'kasa', name: 'Kasa', accountType: 1 }, { id: 'banka', name: 'Banka', accountType: 2 }],
      blocks: [{ name: 'H Blok', units: ['H-1'] }, { name: 'G Blok', units: ['G-1'] }], notEmpty: []
    });
    await picking;
    expect(component.accountId).toBe('banka');

    component.pkg.set({ units: [{ id: 1, block: 'H', number: 1, floor: 1 }, { id: 2, block: 'G', number: 1, floor: 1 }, { id: 3, block: 'G', number: 0, floor: 0 }], people: [], incomes: [], expenses: [] });
    (component as unknown as { guessBlocks(): void }).guessBlocks();
    expect(component.blockMap()).toEqual({ G: 'G Blok', H: 'H Blok' });
    expect(component.missing().map(m => m.key)).toEqual(['G-0']);
    expect(component.dryOk()).toBe(false);

    const dry = component.run(true);
    const request = http.expectOne(r => r.method === 'POST');
    expect(request.request.body.options).toMatchObject({ financialAccountId: 'banka', paymentMethod: 2, dryRun: true, newUnits: [{ block: 'G', number: 0, unitType: 4 }] });
    request.flush({ dryRun: true, units: [], warnings: [] });
    await dry;
    expect(component.dryOk()).toBe(true);

    // Changing an option asks for a new dry run.
    component.setType('G-0', 1);
    expect(component.dryOk()).toBe(false);
    http.verify();
  });
});
