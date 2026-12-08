import test from 'node:test';
import assert from 'node:assert/strict';
import { existsSync, readdirSync, readFileSync } from 'node:fs';

// ADR-003 B4a (08.12.2026): the curriculum is managed only in the curriculum service. Koçluk's curriculum administration
// (the 4c endpoints that answered 409 after the cut-over, the imports, the outcome catalog and the target-school editing)
// is removed; Koçluk keeps the student data and reads the curriculum through the shared client.
const read = path => readFileSync(new URL(`../../${path}`, import.meta.url), 'utf8');
const controllers = 'services/coaching-service/Coaching.API/Controllers/';

test('Koçluk has no endpoint that reads or writes the curriculum for administration', () => {
  for (const file of ['CoachingCurriculumManagementAdminController.cs', 'CoachingCatalogAdministrationControllers.cs',
    'CoachingCatalogImportAdminController.cs', 'CoachingCatalogManagementAdminController.cs', 'CoachingCatalogDeletionAdminController.cs',
    'CoachingOutcomeAdminController.cs', 'CoachingCurriculumAdminController.cs', 'CoachingCatalogAdminController.cs',
    'CoachingCurriculumSyncAdminController.cs', 'CoachingCurriculumShadowAdminController.cs'])
    assert.equal(existsSync(new URL(`../../${controllers}${file}`, import.meta.url)), false, `${file} is removed.`);
  for (const file of readdirSync(new URL(`../../${controllers}`, import.meta.url)))
    assert.doesNotMatch(read(controllers + file),
      /\[Route\("api\/coaching-admin\/(catalog|curriculum-management|curriculum-sync|curriculum-shadow|outcomes|curricula|catalog-imports)/, file);
  assert.equal(existsSync(new URL('../../services/coaching-service/Coaching.API/Security/CurriculumOwnedWriteAttribute.cs', import.meta.url)), false);
  assert.equal(existsSync(new URL('../../services/coaching-service/Coaching.Infrastructure/Catalogs', import.meta.url)), false,
    'No catalog services, importers, sync or shadow code remain in Koçluk.');
  assert.equal(existsSync(new URL('../../tools/Coaching.Catalog', import.meta.url)), false, 'The Koçluk catalog import tool is removed.');
});

test('the student side reads published outcomes through the shared client', () => {
  const reader = read('services/coaching-service/Coaching.Infrastructure/StudyPlanning/StudyOutcomeReader.cs');
  assert.match(reader, /ReadPublishedAsync\(ICurriculumClient curriculum/);
  assert.doesNotMatch(reader, /StudyCatalog(Outcomes|TopicOutcomes|Topics)|OutcomeDurationEstimates/, 'No read of Koçluk\'s old catalog tables.');
  assert.match(read(controllers + 'StudyOutcomeCatalogController.cs'), /StudyOutcomeReader\.ReadPublishedAsync\(curriculum,/);
  assert.match(read('.github/workflows/ci.yml'), /node --test tests\/E2E\/curriculum-cutover\.contract\.test\.mjs/);
});
