import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { CoachingCatalogService } from './coaching-catalog.service';
import { environment } from '../../../environments/environment';

// ADR-003 A4b: LGS schools are the curriculum service's target catalog; they are switched off, never deleted.
describe('CoachingCatalogService (LGS schools)', () => {
  const root = `${environment.apiUrl}/curriculum/v1/management/targets/schools`;
  const school = { id: 'record', source: 'mebi-lgs', sourceId: '06-1', name: 'Ankara Fen Lisesi', city: 'Ankara', district: 'Çankaya', provinceId: '6',
    districtId: '1', minimumScore: 480.5, scoreYear: 2026, isActive: false };

  function setup() {
    TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting()] });
    return { http: TestBed.inject(HttpTestingController), service: TestBed.inject(CoachingCatalogService) };
  }

  it('reads, creates, edits and switches a school in the curriculum service', () => {
    const { http, service } = setup();
    let received = '';
    service.get('schools', 'record').subscribe(result => received = `${result.fingerprint}:${result.data.name}:${result.data.minimumScore}`);
    http.expectOne(`${root}/record`).flush({ fingerprint: 'hash', data: school });
    expect(received).toBe('hash:Ankara Fen Lisesi:480.5');
    const body = { name: 'Ankara Fen Lisesi', reason: 'Yeni kayıt', provinceId: '6', districtId: '1' };
    service.create('schools', body).subscribe();
    const post = http.expectOne(root);
    expect(post.request.method).toBe('POST'); expect(post.request.body).toEqual(body);
    post.flush({ fingerprint: 'hash', data: school });
    service.update('schools', 'record', { ...body, fingerprint: 'hash' }).subscribe();
    const put = http.expectOne(`${root}/record`);
    expect(put.request.method).toBe('PUT'); expect(put.request.body.fingerprint).toBe('hash');
    put.flush({ fingerprint: 'hash2', data: school });
    service.setActive('schools', 'record', { fingerprint: 'hash2', reason: 'Yayın onayı', isActive: true }).subscribe();
    const patch = http.expectOne(`${root}/record/status`);
    expect(patch.request.method).toBe('PATCH'); expect(patch.request.body.isActive).toBe(true);
    patch.flush({ fingerprint: 'hash3', data: { ...school, isActive: true } });
    http.verify();
  });

  it('keeps a false active filter, sends the curriculum service paging and maps its page', () => {
    const { http, service } = setup();
    let count = -1; let city = '';
    service.list('schools', { pageNumber: 2, pageSize: 25, isActive: false, search: '' }).subscribe(result => { count = result.totalCount; city = result.items[0].city ?? ''; });
    const request = http.expectOne(r => r.url === root);
    expect(request.request.params.get('active')).toBe('false');
    expect(request.request.params.get('page')).toBe('2');
    expect(request.request.params.get('pageSize')).toBe('25');
    expect(request.request.params.has('search')).toBe(false);
    request.flush({ items: [school], total: 26, page: 2, pageSize: 25 });
    expect(count).toBe(26); expect(city).toBe('Ankara');
    http.verify();
  });
});
