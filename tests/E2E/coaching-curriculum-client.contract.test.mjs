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
