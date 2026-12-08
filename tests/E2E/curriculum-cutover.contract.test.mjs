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

// ADR-003 B4c (08.12.2026): Koçluk's model has no catalog tables. The migration moves them whole to a backup schema
// (nothing is deleted); dropping that schema is a manual step after the cut-over is verified.
test('Koçluk\'s catalog tables leave its model and are kept in a backup schema', () => {
  const infra = 'services/coaching-service/Coaching.Infrastructure/Data/';
  const context = read(infra + 'CoachingDbContext.cs');
  assert.doesNotMatch(context, /DbSet<(StudyCatalog\w*|OfficialCurriculum\w*|OutcomeDurationEstimate|CurriculumVersion|CurriculumShadowRun|CurriculumSyncEntry)>/);
  assert.doesNotMatch(read(infra + 'Migrations/CoachingDbContextModelSnapshot.cs'), /"coaching\.study_catalog_|ToTable\("study_catalog_/);
  const migration = read(infra + 'Migrations/20261209090000_CurriculumCopyToBackupSchema.cs');
  assert.match(migration, /BackupSchema = "coaching_curriculum_backup"/);
  assert.match(migration, /SET SCHEMA/);
  assert.doesNotMatch(migration, /DROP TABLE|DropTable\(/, 'The tables are moved, not dropped.');
  for (const file of ['StudyCatalog.cs', 'StudyCatalogOutcome.cs', 'CurriculumShadowRun.cs', 'CurriculumSyncEntry.cs'])
    assert.equal(existsSync(new URL(`../../services/coaching-service/Coaching.Domain/Entities/${file}`, import.meta.url)), false, file);
});

// ADR-003 B4c-2 (08.12.2026): the target catalog and score models are the curriculum service's (B2); Koçluk keeps only the
// chosen target's id. Its old tables move whole to the same backup schema.
test('Koçluk\'s target catalog and score models leave its model and are kept in the backup schema', () => {
  const infra = 'services/coaching-service/Coaching.Infrastructure/';
  assert.doesNotMatch(read(infra + 'Data/CoachingDbContext.cs'), /DbSet<Target(CatalogEntry|School|UniversityProgram)>/);
  assert.doesNotMatch(read(infra + 'Data/Migrations/CoachingDbContextModelSnapshot.cs'), /ToTable\("(target_catalog|score_models|score_model_versions)"/);
  for (const file of ['Coaching.Domain/Entities/TargetCatalog.cs', 'Coaching.Domain/Entities/TargetAdmissions.cs',
    'Coaching.Infrastructure/Data/Configurations/TargetCatalogConfigurations.cs', 'Coaching.Infrastructure/Configurations/CoachingScoreModelConfiguration.cs'])
    assert.equal(existsSync(new URL(`../../services/coaching-service/${file}`, import.meta.url)), false, file);
  assert.doesNotMatch(read('services/coaching-service/Coaching.Domain/Entities/CoachingScoreModel.cs'), /class CoachingScoreModel/);
  const migration = read(infra + 'Data/Migrations/20261209100000_TargetCatalogToBackupSchema.cs');
  assert.match(migration, /"score_model_versions", "score_models", "target_catalog"/);
  assert.match(migration, /SET SCHEMA \{CurriculumCopyToBackupSchema\.BackupSchema\}/);
  assert.doesNotMatch(migration, /DROP TABLE|DropTable\(|DROP SCHEMA/, 'Moved, not dropped.');
});
