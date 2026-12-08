import test from 'node:test';
import assert from 'node:assert/strict';
import { existsSync, readFileSync } from 'node:fs';

// ADR-003, step 4b: "Müfredat Yönetimi" in the curriculum service. The behaviour is tested against PostgreSQL in
// tests/Integration/Curriculum.IntegrationTests/CurriculumManagementTests.cs; this guards the decisions of 07.12.2026.
const read = path => readFileSync(new URL(`../../${path}`, import.meta.url), 'utf8');
const endpoints = read('services/curriculum-service/Curriculum.API/CurriculumEndpoints.cs');
const service = read('services/curriculum-service/Curriculum.Infrastructure/CurriculumManagementService.cs');

test('the tree is managed by the system admin under /api/curriculum/v1/management, and nothing is deleted', () => {
  assert.match(endpoints, /var management = admin\.MapGroup\("\/management"\)/, 'Under the SystemAdmin group.');
  assert.doesNotMatch(endpoints, /management\.MapDelete/, 'Nodes are deactivated or archived, never deleted.');
  for (const route of ['"/children"', '"/{kind}/{id:guid}"', '"/{kind}"', '"/{kind}/{id:guid}/move"', '"/{kind}/{id:guid}/status"'])
    assert.ok(endpoints.includes(route), route);
  const tools = read('services/curriculum-service/Curriculum.Infrastructure/CurriculumToolsService.cs');
  for (const code of [service, tools]) assert.doesNotMatch(code, /db\.(Topics|Units|Lessons|Outcomes|Exams|OfficialEditions|OfficialTopics|TopicOutcomes)\.Remove/,
    'Nodes are deactivated and topic–outcome links rejected; only source ids and YKS scopes are removed.');
  for (const route of ['"/links"', '"/links/review"', '"/outcomes/{id:guid}/source"', '"/topics/{id:guid}/yks-scopes"', '"/bulk/status"'])
    assert.ok(endpoints.includes(route), route);
});

test('every edit is one transaction that checks the fingerprint and records one change set with the reason', () => {
  assert.match(service, /BeginTransactionAsync\(IsolationLevel\.ReadCommitted/);
  assert.match(service, /pg_advisory_xact_lock\(4188, 200\)/);
  assert.match(service, /\.Fingerprint != fingerprint\)\s*\n\s*throw Conflict/);
  assert.match(service, /recorder\.RecordAsync\(/);
  assert.match(service, /why\.Length is < 5 or > 500/);
});

test('study data belongs to the curriculum: topic minutes, yield weight and exam sessions are managed here (ADR-003, 07.12.2026)', () => {
  const contracts = read('services/curriculum-service/Curriculum.Application/CurriculumManagementContracts.cs');
  for (const field of ['int? EstimatedMinutes', 'int? YieldWeight', 'CurriculumExamSessionsRequest', 'SaveExamSessionsAsync'])
    assert.ok(contracts.includes(field), `${field} is managed by the curriculum service.`);
  const endpoints = read('services/curriculum-service/Curriculum.API/CurriculumEndpoints.cs');
  assert.match(endpoints, /MapPut\("\/exams\/\{id:guid\}\/sessions"/);
  assert.match(endpoints, /MapGet\("\/exam-sessions"/);
  assert.match(contracts, /bool Copy = false/, 'The admin chooses an in-place move or a copy.');
  assert.match(read('.github/workflows/ci.yml'), /node --test tests\/E2E\/curriculum-management\.contract\.test\.mjs/);
});

test('duration estimates, bulk topic study fields and the quality report are managed here (ADR-003 A4a)', () => {
  const endpoints = read('services/curriculum-service/Curriculum.API/CurriculumEndpoints.cs');
  for (const route of ['MapGet("/outcomes/{id:guid}/estimates"', 'MapPost("/outcomes/{id:guid}/estimates"',
    'MapPut("/outcomes/{id:guid}/estimates/{estimateId:guid}/publication"', 'MapPost("/topics/study"', 'MapGet("/quality"',
    'MapGet("/quality/export.csv"'])
    assert.ok(endpoints.includes(route), route);
  const tools = read('services/curriculum-service/Curriculum.Infrastructure/CurriculumToolsService.cs');
  assert.doesNotMatch(tools, /DurationEstimates\.Remove|TopicOutcomeShares\.Remove/, 'Estimates are withdrawn, never deleted.');
  assert.match(tools, /OutcomeScopeBudget\.Validate\(/, 'A split covers the approved topics exactly.');
  assert.match(tools, /changes\.Upsert\("durationEstimates"/);
  assert.match(tools, /changes\.Upsert\("topicOutcomeShares"/);
  assert.match(tools, /Konu bu arada değişti/, 'A topic changed meanwhile is skipped, not overwritten.');
  const domain = read('services/curriculum-service/Curriculum.Domain/CurriculumStudyData.cs');
  assert.match(domain, /public void Publish\(\)/);
  assert.match(domain, /public static class OutcomeScopeBudget/);
});

test('the admin panel manages the curriculum and the LGS schools only in the curriculum service (ADR-003 A4b)', () => {
  const panel = 'clients/admin-panel/src/app';
  const files = ['core/services/curriculum-management.service.ts', 'core/services/coaching-catalog-admin.service.ts', 'core/services/coaching-catalog.service.ts',
    'features/dashboard/pages/coaching-curriculum-manager.component.ts', 'features/dashboard/pages/coaching-curriculum-manager.service.ts',
    'features/dashboard/pages/coaching-curriculum.component.ts', 'features/dashboard/pages/coaching-outcome-approvals.ts',
    'features/dashboard/pages/coaching-yks-scope-editor.ts', 'features/dashboard/pages/coaching-catalog.ts'];
  for (const file of files) {
    const code = read(`${panel}/${file}`);
    assert.doesNotMatch(code, /coaching-admin\/(curriculum-management|curriculum-sync|outcomes|curricula|catalog)/, `${file} still calls Koçluk's curriculum routes.`);
    assert.doesNotMatch(code, /CoachingCurriculumOwnerService/, `${file} still switches between Koçluk and the curriculum service.`);
  }
  assert.match(read(`${panel}/core/services/curriculum-management.service.ts`), /\/curriculum\/v1\/management/);
  assert.match(read(`${panel}/core/services/coaching-catalog.service.ts`), /\/curriculum\/v1\/management\/targets\/schools/);
  for (const gone of ['core/services/coaching-curriculum-owner.service.ts', 'features/dashboard/pages/coaching-outcomes.component.ts',
    'features/dashboard/pages/coaching-catalog-import.ts'])
    assert.equal(existsSync(new URL(`../../${panel}/${gone}`, import.meta.url)), false, `${gone} is removed.`);
  const manager = read(`${panel}/features/dashboard/pages/coaching-curriculum-manager.component.ts`);
  assert.doesNotMatch(manager, /http\.delete|remove\(\)|deleteEstimate/, 'Nodes, links and estimates are never deleted.');
});

// ADR-003 A4 (09.12.2026): bulk import of the tree, the change history and Koçluk's usage counts.
test('the Müfredat section imports a tree with a reviewed fingerprint, shows the history and asks Koçluk for usage', () => {
  const endpoints = readFileSync(new URL('../../services/curriculum-service/Curriculum.API/CurriculumEndpoints.cs', import.meta.url), 'utf8');
  for (const route of ['"/change-sets"', '"/change-sets/{sequence:long}"', '"/imports/template"', '"/imports/preview"', '"/imports/apply"'])
    assert.ok(endpoints.includes(route), route);
  const imports = readFileSync(new URL('../../services/curriculum-service/Curriculum.Infrastructure/CurriculumImportService.cs', import.meta.url), 'utf8');
  assert.match(imports, /request\.Fingerprint != plan\.Preview\.Fingerprint/, 'Apply only what was previewed.');
  assert.match(imports, /pg_advisory_xact_lock\(4188, 200\)/, 'The same lock as every tree edit.');
  assert.doesNotMatch(imports, /\.Remove\(|SetActive\(false\)|MoveTo\(/, 'An import never deletes, deactivates or moves.');
  const usage = readFileSync(new URL('../../services/coaching-service/Coaching.API/Controllers/CoachingCurriculumUsageController.cs', import.meta.url), 'utf8');
  assert.match(usage, /Authorize\(Roles = "SystemAdmin"\), Route\("api\/coaching-admin\/curriculum-usage"\)/);
  const routes = readFileSync(new URL('../../clients/admin-panel/src/app/features/dashboard/dashboard.routes.ts', import.meta.url), 'utf8');
  assert.match(routes, /coaching\/curriculum-history/);
  assert.match(routes, /coaching\/curriculum-import/);
});
