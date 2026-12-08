import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';

// ADR-003, step 4c: once the curriculum service owns the curriculum, Koçluk's curriculum write endpoints answer 409; Koçluk's
// own fields (topic minutes and yield weight, exam sessions, duration estimates, target schools) stay editable in Koçluk.
const read = path => readFileSync(new URL(`../../${path}`, import.meta.url), 'utf8');
const controllers = 'services/coaching-service/Coaching.API/Controllers/';
const guarded = (file, route) => {
  const source = read(controllers + file);
  const at = source.indexOf(route);
  assert.ok(at > 0, `${file}: ${route}`);
  const before = source.slice(Math.max(0, source.lastIndexOf('\n', source.lastIndexOf('\n', at) - 1) - 200), at);
  return /\[CurriculumOwnedWrite\(/.test(before.split('\n').slice(-2).join('\n'));
};

test('every Koçluk endpoint that writes curriculum data is guarded', () => {
  for (const [file, routes] of Object.entries({
    'CoachingCurriculumManagementAdminController.cs': ['[HttpPost("{kind}"),', '[HttpPut("{kind}/{id:guid}"),', '[HttpPost("{kind}/{id:guid}/move"),',
      '[HttpPut("{kind}/{id:guid}/status"),', '[HttpDelete("{kind}/{id:guid}"),'],
    'CoachingCatalogAdministrationControllers.cs': ['[HttpPost("bulk/status"),', '[HttpPost("mappings/bulk"),', '[HttpDelete("mappings/{topic:guid}/{outcome:guid}"),',
      '[HttpPut("{outcome:guid}/source"),', '[HttpPut("topics/{topic:guid}/yks-scopes"),'],
    'CoachingCatalogImportAdminController.cs': ['[HttpPost("approve"),', '[HttpPost("publish"),'],
    'CoachingCatalogManagementAdminController.cs': ['[HttpPost("{kind}")]', '[HttpPut("{kind}/{id:guid}")]', '[HttpPatch("{kind}/{id:guid}/status")]'],
    'CoachingCatalogDeletionAdminController.cs': ['[HttpDelete("{kind}/{id:guid}")]'],
    'CoachingOutcomeAdminController.cs': ['[HttpPost("import"),', '[HttpPut("mappings/{topic:guid}/{outcome:guid}"),'],
    'CoachingCurriculumAdminController.cs': ['[HttpPost]', '[HttpPut("{id:guid}/publication")]'],
  })) for (const route of routes) assert.ok(guarded(file, route), `${file} ${route} must carry [CurriculumOwnedWrite]`);
});

test('Koçluk\'s own fields stay open, and target schools are never refused', () => {
  for (const [file, route] of [
    ['CoachingCatalogAdministrationControllers.cs', '[HttpPatch("topics/bulk"),'],
    ['CoachingCurriculumManagementAdminController.cs', '[HttpPut("exams/{id:guid}/sessions"),'],
    ['CoachingCurriculumManagementAdminController.cs', '[HttpPut("outcomes/{outcome:guid}/estimates/{estimate:guid}/publication"),'],
    ['CoachingOutcomeAdminController.cs', '[HttpPost("{outcome:guid}/estimates"),'],
  ]) assert.ok(!guarded(file, route), `${file} ${route} stays Koçluk's`);
  assert.match(read(controllers + 'CoachingCatalogManagementAdminController.cs'), /\[CurriculumOwnedWrite\("schools"\)\]/);
  const filter = read('services/coaching-service/Coaching.API/Security/CurriculumOwnedWriteAttribute.cs');
  assert.match(filter, /StatusCode = StatusCodes\.Status409Conflict/);
  const ownership = read('services/coaching-service/Coaching.Infrastructure/Catalogs/CurriculumOwnership.cs');
  assert.match(ownership, /if \(!configuration\.GetValue\("Curriculum:Sync:Enabled", false\)\) return false;/, 'Turning the feed off is the rollback.');
  assert.match(read('.github/workflows/ci.yml'), /node --test tests\/E2E\/curriculum-cutover\.contract\.test\.mjs/);
});
