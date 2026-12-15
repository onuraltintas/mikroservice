import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { ToasterService } from '../../core/services/toaster.service';
import { SiteFilesComponent } from './site-files.component';

// 15.12.2026: what a site stores, and deleting it with a reason.
describe('SiteFilesComponent', () => {
  let http: HttpTestingController;
  const toaster = { confirm: vi.fn(async () => true), success: vi.fn(), error: vi.fn() };

  beforeEach(() => {
    TestBed.configureTestingModule({
      imports: [SiteFilesComponent],
      providers: [provideHttpClient(), provideHttpClientTesting(), { provide: ToasterService, useValue: toaster }]
    });
    http = TestBed.inject(HttpTestingController);
  });

  it('lists a kind and deletes one file with the reason the admin wrote', async () => {
    const component = TestBed.createComponent(SiteFilesComponent).componentInstance;
    const picking = component.pick('p1');
    http.expectOne('/api/site-management/v1/admin/properties/p1/files').flush([{ kind: 'dekont', count: 1, bytes: 2048, oldest: '2025-01-01T00:00:00Z' }]);
    await picking;
    expect(component.summary()[0].count).toBe(1);
    expect(component.size(2048)).toBe('2 KB');

    const opening = component.open('dekont');
    http.expectOne('/api/site-management/v1/admin/properties/p1/files/dekont')
      .flush([{ id: 'f1', kind: 'dekont', fileName: 'dekont.pdf', contentType: 'application/pdf', bytes: 2048, uploadedAtUtc: '2025-01-01T00:00:00Z', owner: 'x' }]);
    await opening;

    component.reason = 'KVKK talebi';
    const deleting = component.deleteOne(component.files()[0]);
    await Promise.resolve();
    const request = http.expectOne(r => r.method === 'POST');
    expect(request.request.body).toEqual({ kind: 'dekont', id: 'f1', before: null, reason: 'KVKK talebi' });
    request.flush({ deleted: 1 });
    await Promise.resolve(); await Promise.resolve();
    http.expectOne('/api/site-management/v1/admin/properties/p1/files').flush([{ kind: 'dekont', count: 0, bytes: 0, oldest: null }]);
    await Promise.resolve(); await Promise.resolve();
    http.expectOne('/api/site-management/v1/admin/properties/p1/files/dekont').flush([]);
    await deleting;
    expect(toaster.success).toHaveBeenCalledWith('1 dosya silindi.');
    http.verify();
  });
});
