import { test } from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';

// ADR-003 B3.1: Koçluk reads the curriculum and the targets from the curriculum service through the shared client.
const read = path => readFileSync(new URL(`../../${path}`, import.meta.url), 'utf8');

test('Koçluk registers the shared curriculum client and its image builds with it', () => {
  assert.match(read('services/coaching-service/Coaching.Infrastructure/Coaching.Infrastructure.csproj'),
    /EduPlatform\.Shared\.Curriculum\\EduPlatform\.Shared\.Curriculum\.csproj/);
  const di = read('services/coaching-service/Coaching.Infrastructure/DependencyInjection.cs');
  assert.match(di, /services\.AddCurriculumClient\(configuration, refreshCache: configuration\.GetValue\("Curriculum:Client:RefreshCache", false\)\)/);
  assert.match(read('services/coaching-service/Dockerfile'), /COPY \["shared\/EduPlatform\.Shared\.Curriculum\/EduPlatform\.Shared\.Curriculum\.csproj"/);
  const overlay = read('docker-compose.curriculum.yml');
  assert.match(overlay, /Services__CurriculumService=http:\/\/curriculum-service:8080/);
  assert.match(overlay, /Curriculum__Client__RefreshCache=true/);
  // A service's own clock is kept (Koçluk's tests replace it).
  assert.match(read('shared/EduPlatform.Shared.Curriculum/CurriculumClientRegistration.cs'), /TryAddSingleton\(TimeProvider\.System\)/);
});

test('Koçluk tests have an in-memory curriculum service that scores with the curriculum service\'s own calculator', () => {
  const fake = read('tests/Shared.Curriculum.Testing/InMemoryCurriculumClient.cs');
  assert.match(fake, /public sealed class InMemoryCurriculumClient : ICurriculumClient/);
  assert.match(fake, /ScoreCalculator\.Calculate\(/);
  for (const project of ['tests/Integration/Coaching.Curriculum.IntegrationTests/Coaching.Curriculum.IntegrationTests.csproj',
    'tests/Integration/Identity.API.IntegrationTests/Identity.API.IntegrationTests.csproj'])
    assert.match(read(project), /Shared\.Curriculum\.Testing\/Shared\.Curriculum\.Testing\.csproj/, project);
  assert.match(read('EduPlatform.sln'), /Shared\.Curriculum\.Testing\.csproj/);
  assert.match(read('.github/workflows/ci.yml'), /node --test tests\/E2E\/coaching-curriculum-client\.contract\.test\.mjs/);
});

test('B3.2: Koçluk scores through the curriculum service and no longer keeps score model administration', () => {
  const service = read('services/coaching-service/Coaching.Infrastructure/Management/CoachingScoreEstimateService.cs');
  assert.match(service, /curriculum\.ListScoreModelsAsync\(ct\)/);
  assert.match(service, /curriculum\.ScoreAsync\(/);
  assert.doesNotMatch(service, /Set<CoachingScoreModel>|ApplyAsync\(|PreviewAsync\(|RestoreAsync\(/);
  assert.doesNotMatch(read('services/coaching-service/Coaching.API/Controllers/CoachingScoreEstimateController.cs'), /CoachingScoreModelsAdminController/);
  const panel = read('clients/admin-panel/src/app/features/dashboard/pages/coaching-score-models.ts');
  assert.match(panel, /\/curriculum\/v1\/management\/score-models/);
  assert.doesNotMatch(panel, /coaching-admin\/score-models/);
});
