import test from 'node:test';
import assert from 'node:assert/strict';
import { existsSync, readFileSync } from 'node:fs';

// İçerik servisi (ADR-002, 07.12.2026) is built in stages F0–F5 and goes live in one release at the end.
// Until then it must stay out of every environment that does not use its development overlay.
const root = new URL('../../', import.meta.url);
const read = file => readFileSync(new URL(file, root), 'utf8');

test('the gateway has a content cluster and one signed-in route, and loads them only when Content:Enabled is true', () => {
  const proxy = JSON.parse(read('services/api-gateway/appsettings.json')).ReverseProxy;
  assert.equal(proxy.Clusters['content-cluster']?.Destinations.destination1.Address, 'http://localhost:5012');
  assert.deepEqual(proxy.Routes['content-route'], { ClusterId: 'content-cluster', Match: { Path: '/api/content/{**catch-all}' } });
  const routes = Object.entries(proxy.Routes).filter(([, route]) => route.ClusterId === 'content-cluster').map(([name]) => name);
  // ADR-004 L1.1: the sandbox and the student media are open without a session (the signed token in the address is
  // the key); nothing else of the content service is.
  assert.deepEqual(routes, ['content-route', 'content-sandbox-route', 'content-media-route']);
  // 10.12.2026: both answer only on the sandbox host (SandboxEndpoints checks Request.Host), so the gateway keeps the
  // visitor's Host; YARP would otherwise send the destination's (content-service) and every request would get 404.
  assert.deepEqual(proxy.Routes['content-sandbox-route'], { ClusterId: 'content-cluster', AuthorizationPolicy: 'Anonymous', Match: { Path: '/api/content/sandbox/{**catch-all}' }, Transforms: [{ RequestHeaderOriginalHost: 'true' }] });
  assert.deepEqual(proxy.Routes['content-media-route'], { ClusterId: 'content-cluster', AuthorizationPolicy: 'Anonymous', Match: { Path: '/api/content/media/{**catch-all}' }, Transforms: [{ RequestHeaderOriginalHost: 'true' }] });

  const routing = read('services/api-gateway/Configuration/OptionalProductRouting.cs');
  assert.match(routing, /new\("Content:Enabled", "content-cluster", "\/api\/content"\)/);
  assert.match(routing, /Products = \[[^\]]*\bContent\b[^\]]*\]/);
});

test('the service keeps everything but health for the system admin', () => {
  const program = read('services/content-service/Content.API/Program.cs');
  assert.match(program, /AddPolicy\(ContentPolicies\.Admin, policy => policy\.RequireAuthenticatedUser\(\)\s*\.RequireRole\("SystemAdmin"\)/);
  assert.match(program, /--migrate-only/);
  assert.equal((program.match(/AllowAnonymous\(\)/g) ?? []).length, 2, 'Only /health/live and /health/ready are open.');
  const endpoints = read('services/content-service/Content.API/ContentEndpoints.cs');
  assert.doesNotMatch(endpoints, /AllowAnonymous/);
  assert.match(endpoints, /MapGroup\(Prefix\)\.RequireAuthorization\(ContentPolicies\.Admin\)/);
  assert.equal([...endpoints.matchAll(/\bapp\.Map(Get|Post|Put|Delete)\(/g)].length, 0, 'Every endpoint hangs off the admin group.');
});

test('ADR-002 F5: the learning service reaches its routes only with the service key', () => {
  const learning = read('services/content-service/Content.API/LearningEndpoints.cs');
  assert.match(learning, /MapGroup\(Prefix\)\.AllowAnonymous\(\)\.AddEndpointFilter\([\s\S]*?InternalServiceAuthentication\.IsValid\([\s\S]*?Results\.Unauthorized\(\)/);
  assert.match(learning, /Prefix = "\/internal\/content\/v1"/);
});

test('ADR-002 F4 and ADR-004 L1.1: the sandbox and the media files are the visitor routes, only with a signed token on the sandbox host', () => {
  const sandbox = read('services/content-service/Content.API/SandboxEndpoints.cs');
  assert.equal((sandbox.match(/AllowAnonymous\(\)/g) ?? []).length, 3);
  assert.match(sandbox, /MapGet\("\/api\/content\/media\/\{token\}\/file"/);
  assert.match(sandbox, /MapGet\("\/api\/content\/media\/\{token\}\/hls\/\{\*\*path\}"/);
  assert.equal((sandbox.match(/if \(!OnSandboxHost\(context, options\)/g) ?? []).length, 2, 'Media answer only on the sandbox host.');
  assert.match(sandbox, /MapGet\("\/api\/content\/sandbox\/\{token\}\/\{\*\*path\}"/);
  assert.match(sandbox, /options\.Host[\s\S]*?Results\.NotFound\(\)/, 'Other hosts get nothing.');
  assert.match(sandbox, /tokens\.Check\(token\)[\s\S]*?Forbidden/);
  assert.match(sandbox, /Content-Security-Policy"\] = \$"sandbox allow-scripts/);
});

test('the content service is released as its own overlay, only where its database is configured', () => {
  // Release 09.12.2026 (docs/CONTENT_RELEASE_RUNBOOK.md): the base files stay without it; a server joins by setting
  // CONTENT_CONNECTION_STRING and the content keys in .env.
  for (const file of ['docker-compose.yml', 'docker-compose.production.yml', 'docker-compose.staging.yml'])
    assert.doesNotMatch(read(file), /content-service|Content__Enabled/, `${file}: the content service stays in its own overlay.`);
  const pull = read('infrastructure/scripts/pull-release-images.sh');
  assert.doesNotMatch(pull, /services="identity-service[^"]*content-service/, 'Not part of every stack.');
  assert.match(pull, /if grep -q '\^CONTENT_CONNECTION_STRING=' \.env; then[\s\S]*?services="\$services content-service content-worker"[\s\S]*?overlays="\$overlays -f docker-compose\.content\.production\.yml"[\s\S]*?fi/);
  for (const key of ['CONTENT_MEDIA_PATH', 'CONTENT_MINIO_PASSWORD', 'CONTENT_SANDBOX_HOST', 'CONTENT_SANDBOX_KEY']) assert.match(pull, new RegExp(key));
  assert.match(pull, /extra="content-minio"/, 'The MinIO image is pulled with the release, without a commit check.');
  const images = read('.github/workflows/production-images.yml');
  assert.match(images, /name: content-service, context: \., dockerfile: services\/content-service\/Dockerfile \}/);
  assert.match(images, /name: content-worker, context: \., dockerfile: services\/content-service\/Dockerfile, target: worker \}/);
  assert.match(images, /target: \$\{\{ matrix\.target \}\}/);
  assert.match(read('services/content-service/Dockerfile'), /AS worker\n[\s\S]*ffmpeg/);

  const overlay = read('docker-compose.content.yml');
  assert.match(overlay, /content-migrations:[\s\S]*?command: \["--migrate-only"\]/);
  assert.match(overlay, /content-service:[\s\S]*?content-migrations:\s*\n\s+condition: service_completed_successfully/);
  assert.match(overlay, /POSTGRES_PASSWORD: \$\{CONTENT_DB_PASSWORD:\?/, 'The content database has its own required password.');
  assert.match(overlay, /Content__Enabled=true/);
  assert.match(overlay, /ReverseProxy__Clusters__content-cluster__Destinations__destination1__Address=http:\/\/content-service:8080/);
  assert.match(overlay, /127\.0\.0\.1:\$\{CONTENT_PORT:-5012\}:8080/);
});

test('CI builds, tests and checks the migrations of the content service', () => {
  const ci = read('.github/workflows/ci.yml');
  assert.match(ci, /- name: content\s*\n\s*project: services\/content-service\/Content\.API\/Content\.API\.csproj/);
  assert.match(ci, /dotnet test tests\/Integration\/Content\.IntegrationTests\/Content\.IntegrationTests\.csproj/);
  assert.match(ci, /--project services\/content-service\/Content\.Infrastructure\/Content\.Infrastructure\.csproj/);
  assert.match(ci, /dockerfile: services\/content-service\/Dockerfile/);
  assert.match(ci, /node --test tests\/E2E\/content-service-wiring\.contract\.test\.mjs/);
});

// ADR-003 C (08.12.2026): the content service reads the curriculum only through the shared client, like every service.
test('the content service asks the curriculum only through the shared client', () => {
  const api = 'services/content-service/Content.API/';
  assert.equal(existsSync(new URL(`../../${api}CurriculumDirectoryClient.cs`, import.meta.url)), false, 'No own HTTP client to curriculum-service.');
  const program = readFileSync(new URL(`../../${api}Program.cs`, import.meta.url), 'utf8');
  assert.match(program, /AddCurriculumClient\(builder\.Configuration\)/);
  assert.match(program, /AddScoped<ICurriculumDirectory, CurriculumDirectory>\(\)/);
  assert.doesNotMatch(program, /internal\/curriculum\/v1/);
  assert.match(readFileSync(new URL(`../../${api}Content.API.csproj`, import.meta.url), 'utf8'), /EduPlatform\.Shared\.Curriculum\.csproj/);
  for (const file of ['CurriculumDirectory.cs', 'ContentEndpoints.cs'])
    assert.doesNotMatch(readFileSync(new URL(`../../${api}${file}`, import.meta.url), 'utf8'), /HttpClient|internal\/curriculum/, file);
});

test('the production overlay is ready for the single release: own database, media disk, sandbox host, worker', () => {
  const overlay = read('docker-compose.content.production.yml');
  assert.match(overlay, /CONTENT_CONNECTION_STRING: \$\{CONTENT_CONNECTION_STRING:\?/);
  assert.match(overlay, /\$\{CONTENT_MEDIA_PATH:\?[^}]*\}:\/data/);
  assert.match(overlay, /Content__Sandbox__Host: \$\{CONTENT_SANDBOX_HOST:\?/);
  assert.match(overlay, /Content__Sandbox__SigningKey: \$\{CONTENT_SANDBOX_KEY:\?/);
  assert.match(overlay, /content-worker:[\s\S]*?\/content-worker:\$\{CONTENT_WORKER_TAG:-\$\{RELEASE_TAG/);
  assert.doesNotMatch(overlay, /ports:/, 'Nothing is published on the host; the gateway reaches the service on the network.');
});

test('the panel installs one Ketcher version: a mismatched part breaks the editor in the production build', () => {
  // Browser test 09.12.2026: ketcher-react's "*" peer dependency resolved ketcher-macromolecules 3.14.0 next to core 3.21.0,
  // and the drawing editor stopped on a missing CoreEditor.provideEditorInstance.
  const lock = JSON.parse(readFileSync(new URL('../../clients/admin-panel/package-lock.json', import.meta.url), 'utf8'));
  const versions = Object.entries(lock.packages).filter(([path]) => /^node_modules\/ketcher-[a-z]+$/.test(path)).map(([path, p]) => `${path.slice(13)}@${p.version}`);
  assert.ok(versions.length >= 4, versions.join(', '));
  assert.equal(new Set(versions.map(v => v.split('@')[1])).size, 1, versions.join(', '));
  const declared = JSON.parse(readFileSync(new URL('../../clients/admin-panel/package.json', import.meta.url), 'utf8')).dependencies;
  for (const name of ['ketcher-core', 'ketcher-react', 'ketcher-standalone', 'ketcher-macromolecules']) assert.match(declared[name] ?? '', /^\d+\.\d+\.\d+$/, name);
});
