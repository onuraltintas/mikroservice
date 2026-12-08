import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';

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
