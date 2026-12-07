import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { CoachingCurriculumOwnerService } from './coaching-curriculum-owner.service';
import { CoachingCatalogAdminService } from './coaching-catalog-admin.service';

/** ADR-003, step 4c: once the curriculum service owns the curriculum, "Müfredat Yönetimi" writes there and Koçluk applies at once. */
describe('CoachingCurriculumOwnerService', () => {
  let http: HttpTestingController; let owner: CoachingCurriculumOwnerService; let admin: CoachingCatalogAdminService;
  beforeEach(() => {
    TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting()] });
    http = TestBed.inject(HttpTestingController); owner = TestBed.inject(CoachingCurriculumOwnerService); admin = TestBed.inject(CoachingCatalogAdminService);
  });
  afterEach(() => http.verify());

  it('owns the curriculum only when Koçluk applies the feed and has started it', () => {
    let owned: boolean | undefined;
    owner.load().subscribe(v => owned = v);
    http.expectOne('/api/coaching-admin/curriculum-sync').flush({ data: { enabled: true, appliedSequence: null } });
    expect(owned).toBe(false);
    owner.load().subscribe(v => owned = v);
    http.expectOne('/api/coaching-admin/curriculum-sync').flush({ data: { enabled: true, appliedSequence: 12 } });
    expect(owned).toBe(true);
    expect(owner.owned()).toBe(true);
    owner.load().subscribe(v => owned = v);
    http.expectOne('/api/coaching-admin/curriculum-sync').flush({ message: 'yok' }, { status: 500, statusText: 'Error' });
    expect(owned).toBe(false);
  });

  it('keeps Koçluk routes while Koçluk owns the curriculum', () => {
    admin.deleteMapping('t1', 'o1', 'Yanlış bağlantı').subscribe();
    const request = http.expectOne('/api/coaching-admin/outcomes/mappings/t1/o1');
    expect(request.request.method).toBe('DELETE');
    request.flush({ data: { deleted: true } });
  });

  it('sends link reviews, sources, YKS scopes and bulk status to the curriculum service and applies the feed after each', () => {
    owner.owned.set(true);
    let skipped: unknown;
    admin.reviewMappings([{ topicId: 't1', outcomeId: 'o1' }], 'approve', 'Kapsam doğru').subscribe(r => skipped = r.skipped);
    const review = http.expectOne('/api/curriculum/v1/management/links/review');
    expect(review.request.body).toEqual({ items: [{ topicId: 't1', outcomeId: 'o1' }], decision: 'approve', reason: 'Kapsam doğru' });
    review.flush({ changed: 0, skipped: [{ id: 't1', otherId: 'o1', reason: 'Bağlantı zaten onaylı.' }], changeSet: null });
    http.expectOne('/api/coaching-admin/curriculum-sync/apply').flush({ data: { applied: 0 } });
    expect(skipped).toEqual([{ topicId: 't1', outcomeId: 'o1', reason: 'Bağlantı zaten onaylı.' }]);

    // A removed link is a rejected link: links are never deleted in the curriculum service.
    admin.deleteMapping('t1', 'o2', 'Yanlış bağlantı').subscribe();
    const reject = http.expectOne('/api/curriculum/v1/management/links/review');
    expect(reject.request.body.decision).toBe('reject');
    reject.flush({ changed: 1, skipped: [], changeSet: 7 });
    http.expectOne('/api/coaching-admin/curriculum-sync/apply').flush({ data: { applied: 1 } });

    let scopes: unknown;
    admin.saveYksScopes('t1', [], 'Kapsam kaldırıldı').subscribe(r => scopes = r);
    http.expectOne('/api/curriculum/v1/management/topics/t1/yks-scopes').flush({ scopes: [], changeSet: 8 });
    http.expectOne('/api/coaching-admin/curriculum-sync/apply').flush({ data: {} });
    expect(scopes).toEqual([]);

    let bulk: unknown;
    admin.bulkStatus({ kind: 'units', ids: ['u1'], active: false, includeDescendants: true, reason: 'Ünite çıktı' }).subscribe(r => bulk = r);
    http.expectOne('/api/curriculum/v1/management/bulk/status').flush({ changed: 0, skipped: [{ id: 'u1', otherId: null, reason: 'Kayıt zaten pasif.' }], changeSet: null });
    // The feed could not be applied (Koçluk is busy): the result still comes back; the 30-second feed catches up.
    http.expectOne('/api/coaching-admin/curriculum-sync/apply').flush({}, { status: 503, statusText: 'Busy' });
    expect(bulk).toEqual({ changed: 0, skipped: [{ id: 'u1', kind: 'units', reason: 'Kayıt zaten pasif.' }] });
  });

  it('edits and moves with the fingerprint the curriculum service shows', () => {
    owner.move('topics', 't1', { destinationId: 'u2', reason: 'Yanlış ünitedeydi', sourceTopicId: null, copy: true }).subscribe();
    http.expectOne('/api/curriculum/v1/management/topics/t1').flush({ kind: 'topics', id: 't1', fingerprint: 'F1' });
    const move = http.expectOne('/api/curriculum/v1/management/topics/t1/move');
    expect(move.request.body).toEqual({ destinationId: 'u2', reason: 'Yanlış ünitedeydi', sourceTopicId: null, copy: true, fingerprint: 'F1' });
    move.flush({ kind: 'topics', id: 't9', fingerprint: 'F2', changeSet: 9 });
  });
});
