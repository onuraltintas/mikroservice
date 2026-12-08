import { test } from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';

// ADR-003 B2 (07.12.2026): targets and placement belong to the curriculum service. Static checks that the module, its
// service routes and its import pack stay in step; tests/E2E/target-import.postgres.test.mjs rehearses the pack itself.
const read = path => readFileSync(new URL(`../../${path}`, import.meta.url), 'utf8');

test('the curriculum service owns exam formats, score types, the target catalog and score models', () => {
  const domain = ['ExamFormats.cs', 'ScoreModels.cs', 'TargetCatalog.cs', 'ScoreCalculator.cs']
    .map(name => read(`services/curriculum-service/Curriculum.Domain/${name}`)).join('\n');
  for (const type of ['class ExamFormats', 'class ScoreModelRules', 'class MinRawScoreRules', 'class ScoreModel', 'class ScoreModelVersion',
    'class TargetUniversityProgram', 'class TargetSchool', 'class ScoreCalculator'])
    assert.ok(domain.includes(type), type);
  const context = read('services/curriculum-service/Curriculum.Infrastructure/CurriculumDbContext.cs');
  for (const set of ['TargetPrograms', 'TargetSchools', 'ScoreModels', 'ScoreModelVersions']) assert.ok(context.includes(`DbSet<`) && context.includes(set), set);
});

test('services read targets and ask for scores on the internal routes, with the service key only', () => {
  const endpoints = read('services/curriculum-service/Curriculum.API/CurriculumEndpoints.cs');
  const service = endpoints.slice(endpoints.indexOf('var service = app.MapGroup(InternalPrefix)'));
  for (const route of ['MapGet("/exam-formats"', 'MapGet("/score-types"', 'MapGet("/targets/programs"', 'MapGet("/targets/schools"',
    'MapPost("/targets/resolve"', 'MapGet("/score-models"', 'MapPost("/score"', 'MapGet("/targets/admissions"',
    'MapGet("/targets/admissions/facets"'])
    assert.ok(service.includes(route), route);
  assert.match(read('services/curriculum-service/Curriculum.API/Program.cs'), /AddScoped<ITargetReader, TargetReader>/);
  const client = read('shared/EduPlatform.Shared.Curriculum/CurriculumClient.cs');
  for (const method of ['ScoreAsync', 'ResolveTargetsAsync', 'ListScoreModelsAsync', 'ListExamFormatsAsync', 'SearchAdmissionsAsync', 'AdmissionFacetsAsync'])
    assert.ok(client.includes(method), method);
  // B3.0: the Turkish folding search moved with the target search.
  assert.match(read('services/curriculum-service/Curriculum.Infrastructure/TurkishSearch.cs'), /public static string Fold\(/);
  assert.match(read('services/curriculum-service/Curriculum.Infrastructure/TargetReader.cs'), /WhereEveryWord\(Text\(q\.Search\)/);
});

test('the system admin manages targets and score models here; targets are switched off, never deleted', () => {
  const endpoints = read('services/curriculum-service/Curriculum.API/CurriculumEndpoints.cs');
  const management = endpoints.slice(endpoints.indexOf('var management = admin.MapGroup("/management")'), endpoints.indexOf('var service = app.MapGroup'));
  for (const route of ['MapPost("/targets/programs"', 'MapPut("/targets/programs/{id:guid}"', 'MapPatch("/targets/programs/{id:guid}/status"',
    'MapPost("/targets/schools"', 'MapPut("/targets/schools/{id:guid}"', 'MapPatch("/targets/schools/{id:guid}/status"', 'MapGet("/targets/audit"',
    'MapGet("/score-models/template"', 'MapPost("/score-models/preview"', 'MapPost("/score-models/apply"', 'MapGet("/score-models/history"',
    'MapPost("/score-models/history/{id:guid}/restore"'])
    assert.ok(management.includes(route), route);
  assert.doesNotMatch(management, /MapDelete\("\/targets/, 'Targets are switched off, never deleted.');
  const service = read('services/curriculum-service/Curriculum.Infrastructure/TargetManagementService.cs');
  assert.doesNotMatch(service, /TargetPrograms\.Remove|TargetSchools\.Remove/);
  assert.match(service, /TargetAuditEntry\.Create/);
  assert.match(read('docker-compose.curriculum.yml'), /Services__IdentityService: http:\/\/identity-service:8080/);
});

test('the target import pack writes exactly the curriculum tables\' columns', () => {
  const ddl = read('tests/E2E/fixtures/curriculum-import/curriculum-schema.sql');
  const columns = table => [...ddl.match(new RegExp(`CREATE TABLE curriculum\\.${table} \\(([\\s\\S]*?)\\n\\);`))[1].matchAll(/^  "(\w+)" /gm)]
    .map(m => m[1]).sort();
  const exported = read('content-packs/target-import/v1/export.sql');
  const keys = { programs: 'target_programs', schools: 'target_schools', scoreModels: 'score_models', scoreModelVersions: 'score_model_versions' };
  for (const [key, table] of Object.entries(keys)) {
    const select = exported.slice(exported.indexOf(`'${key}'`)).match(/\n    SELECT ([\s\S]*?)\n    FROM coaching\./)[1];
    const names = [...select.matchAll(/"(\w+)"(?:\s+AS\s+"(\w+)")?/g)].map(m => m[2] ?? m[1]).sort();
    assert.deepEqual(names, columns(table), table);
  }
  const imported = read('content-packs/target-import/v1/import.sql');
  for (const table of Object.values(keys)) assert.match(imported, new RegExp(`INSERT INTO curriculum\\.${table} AS t`));
  assert.doesNotMatch(imported, /\bDELETE\b/, 'The first import never deletes.');
  assert.match(read('.github/workflows/ci.yml'), /node --test tests\/E2E\/curriculum-targets\.contract\.test\.mjs/);
});
