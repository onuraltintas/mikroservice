import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';

// Müfredat servisi (ADR-003, 07.12.2026): the outcome tree moves out of Koçluk in steps (skeleton, first import,
// shadow mode, cut-over). Until the cut-over it runs only through its development overlay.
const root = new URL('../../', import.meta.url);
const read = file => readFileSync(new URL(file, root), 'utf8');

test('the gateway has a curriculum cluster and one signed-in route, loaded only when Curriculum:Enabled is true', () => {
  const proxy = JSON.parse(read('services/api-gateway/appsettings.json')).ReverseProxy;
  assert.equal(proxy.Clusters['curriculum-cluster']?.Destinations.destination1.Address, 'http://localhost:5013');
  assert.deepEqual(proxy.Routes['curriculum-route'], { ClusterId: 'curriculum-cluster', Match: { Path: '/api/curriculum/{**catch-all}' } });
  const routes = Object.entries(proxy.Routes).filter(([, route]) => route.ClusterId === 'curriculum-cluster').map(([name]) => name);
  assert.deepEqual(routes, ['curriculum-route'], 'Nothing is open to visitors and the internal feed is never routed.');
  const routing = read('services/api-gateway/Configuration/OptionalProductRouting.cs');
  assert.match(routing, /new\("Curriculum:Enabled", "curriculum-cluster", "\/api\/curriculum"\)/);
  assert.match(routing, /Products = \[[^\]]*\bCurriculum\b[^\]]*\]/);
});

test('the tree is for the system admin and the internal routes need the service key', () => {
  const program = read('services/curriculum-service/Curriculum.API/Program.cs');
  assert.match(program, /AddPolicy\(CurriculumPolicies\.Admin, policy => policy\.RequireAuthenticatedUser\(\)\s*\.RequireRole\("SystemAdmin"\)/);
  assert.match(program, /InternalServiceAuthentication\.ValidateConfiguration\(builder\.Configuration\)/);
  assert.match(program, /--migrate-only/);
  const endpoints = read('services/curriculum-service/Curriculum.API/CurriculumEndpoints.cs');
  assert.match(endpoints, /MapGroup\(Prefix\)\.RequireAuthorization\(CurriculumPolicies\.Admin\)/);
  const internal = (endpoints.match(/Map(Get|Post)\(\$"\{InternalPrefix\}\//g) ?? []).length;
  assert.equal(internal, 4, 'The change-set feed and the snapshot (ADR-003, step 3); resolve and placement check (07.12.2026: others ask, they don\'t copy).');
  assert.match(endpoints, /MapGroup\(InternalPrefix\)\.AllowAnonymous\(\)\.AddEndpointFilter\(ServiceKeyOnly\)/,
    'The service read routes (exams, lessons, lesson bundle, sequence) sit in one group behind the service key.');
  assert.equal((endpoints.match(/AllowAnonymous\(\)/g) ?? []).length, internal + 1, 'Only the internal routes skip the user check.');
  assert.equal((endpoints.match(/!?InternalServiceAuthentication\.IsValid\(/g) ?? []).length, internal + 1,
    'Every internal route asks for the service key.');
  assert.match(endpoints, /InternalPrefix = "\/internal\/curriculum\/v1"/);
  assert.match(endpoints, /!InternalServiceAuthentication\.IsValid\(request, configuration\)\s*\?\s*Results\.Unauthorized\(\)/);
});

test('the schema keeps Koçluk ids: the seeded exams use Koçluk\'s seed ids and published nodes are only deactivated', () => {
  const model = read('services/curriculum-service/Curriculum.Infrastructure/CurriculumModel.cs');
  for (const [index, code] of ['LGS', 'TYT', 'AYT', 'YDT', 'TDP'].entries())
    assert.match(model, new RegExp(`f0ca1000-0000-4000-8000-${String(index + 1).padStart(12, '0')}"\\), Code = "${code}"`));
  // ADR-003 B4c: Koçluk no longer maps the catalog; the ids it seeded live on in its migration history.
  const coaching = read('services/coaching-service/Coaching.Infrastructure/Data/Migrations/20261016195911_DynamicCurriculumExams.cs');
  assert.match(coaching, /f0ca1000-0000-4000-8000-000000000001/, 'Koçluk seeded the same ids.');
  assert.doesNotMatch(model, /DeleteBehavior\.Cascade/, 'Nothing in the tree is deleted by cascade.');
});

test('the curriculum service runs in production through its own overlay (ADR-003 A5)', () => {
  for (const file of ['docker-compose.yml', 'docker-compose.production.yml', 'docker-compose.staging.yml'])
    assert.doesNotMatch(read(file), /curriculum-service|Curriculum__Enabled/, `${file}: the curriculum service has its own overlays.`);
  const production = read('docker-compose.curriculum.production.yml');
  assert.match(production, /curriculum-migrations:[\s\S]*?command: \["--migrate-only"\]/);
  assert.match(production, /CURRICULUM_CONNECTION_STRING: \$\{CURRICULUM_CONNECTION_STRING:\?/);
  assert.match(production, /INTERNAL_SERVICE_API_KEY: \$\{INTERNAL_SERVICE_API_KEY:\?/);
  assert.match(production, /coaching-service:\n    environment:\n      Services__CurriculumService: http:\/\/curriculum-service:8080\n      # [^\n]*\n      Curriculum__Client__RefreshCache: "true"/);
  assert.match(production, /curriculum-service:\n        condition: service_healthy/, 'Koçluk starts after the curriculum service is ready.');
  assert.match(production, /Curriculum__Enabled: "true"/);
  assert.doesNotMatch(production, /ports:/, 'Not published on the host.');
  const pull = read('infrastructure/scripts/pull-release-images.sh');
  assert.match(pull, /services="identity-service curriculum-service coaching-service/);
  assert.match(pull, /-f docker-compose\.production\.yml -f docker-compose\.curriculum\.production\.yml/);
  assert.match(pull, /CURRICULUM_CONNECTION_STRING=' \.env \|\| \{/);
  assert.match(read('.github/workflows/production-images.yml'), /name: curriculum-service, context: \., dockerfile: services\/curriculum-service\/Dockerfile/);
  const overlay = read('docker-compose.curriculum.yml');
  assert.match(overlay, /curriculum-migrations:[\s\S]*?command: \["--migrate-only"\]/);
  assert.match(overlay, /curriculum-service:[\s\S]*?curriculum-migrations:\s*\n\s+condition: service_completed_successfully/);
  assert.match(overlay, /POSTGRES_PASSWORD: \$\{CURRICULUM_DB_PASSWORD:\?/);
  assert.match(overlay, /INTERNAL_SERVICE_API_KEY: \$\{INTERNAL_SERVICE_API_KEY:\?/);
  assert.match(overlay, /Curriculum__Enabled=true/);
  assert.match(overlay, /ReverseProxy__Clusters__curriculum-cluster__Destinations__destination1__Address=http:\/\/curriculum-service:8080/);
  assert.match(overlay, /127\.0\.0\.1:\$\{CURRICULUM_PORT:-5013\}:8080/);
});

test('CI builds, tests and checks the migrations of the curriculum service', () => {
  const ci = read('.github/workflows/ci.yml');
  assert.match(ci, /- name: curriculum\s*\n\s*project: services\/curriculum-service\/Curriculum\.API\/Curriculum\.API\.csproj/);
  assert.match(ci, /dotnet test tests\/Integration\/Curriculum\.IntegrationTests\/Curriculum\.IntegrationTests\.csproj/);
  assert.match(ci, /--project services\/curriculum-service\/Curriculum\.Infrastructure\/Curriculum\.Infrastructure\.csproj/);
  assert.match(ci, /dockerfile: services\/curriculum-service\/Dockerfile/);
  assert.match(ci, /node --test tests\/E2E\/curriculum-service-wiring\.contract\.test\.mjs/);
});

test('the shared curriculum client sends the header curriculum-service checks and only reads', () => {
  const client = read('shared/EduPlatform.Shared.Curriculum/CurriculumClient.cs');
  const security = read('shared/EduPlatform.Shared.Security/Services/InternalServiceAuthentication.cs');
  const header = security.match(/HeaderName = "([^"]+)"/)[1];
  assert.match(client, new RegExp(`ServiceKeyHeader = "${header}"`), 'Same service-key header as InternalServiceAuthentication.');
  assert.doesNotMatch(client, /HttpMethod\.(Put|Patch|Delete)/, 'The client never writes: curriculum-service is managed only through its own admin routes.');
  const project = read('shared/EduPlatform.Shared.Curriculum/EduPlatform.Shared.Curriculum.csproj');
  assert.doesNotMatch(project, /PackageReference/, 'Only the shared framework, so every service can take it.');
});
