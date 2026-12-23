import test from 'node:test';
import assert from 'node:assert/strict';
import { existsSync, readFileSync, readdirSync } from 'node:fs';

// Yapay zekâ servisi (ADR-005, 09.12.2026): the one door to every model, ours and the clouds'. It is built in stages
// (A0–A4) behind its development overlay; no production stack runs it until its release.
const root = new URL('../../', import.meta.url);
const read = file => readFileSync(new URL(file, root), 'utf8');

test('the gateway routes only the management API, and only where Ai:Enabled is true', () => {
  const proxy = JSON.parse(read('services/api-gateway/appsettings.json')).ReverseProxy;
  assert.equal(proxy.Clusters['ai-cluster']?.Destinations.destination1.Address, 'http://localhost:5015');
  assert.deepEqual(proxy.Routes['ai-route'], { ClusterId: 'ai-cluster', Match: { Path: '/api/ai/{**catch-all}' } });
  const routes = Object.entries(proxy.Routes).filter(([, route]) => route.ClusterId === 'ai-cluster').map(([name]) => name);
  assert.deepEqual(routes, ['ai-route'], 'Nothing in the AI service is open to visitors, and /internal/ai is never routed.');

  const routing = read('services/api-gateway/Configuration/OptionalProductRouting.cs');
  assert.match(routing, /new\("Ai:Enabled", "ai-cluster", "\/api\/ai"\)/);
  assert.match(routing, /Products = \[[^\]]*\bAi\b[^\]]*\]/);
});

test('the panel API needs a signed-in admin or editor; services need the shared key and say who they are', () => {
  const program = read('services/ai-service/Ai.API/Program.cs');
  assert.match(program, /AddPolicy\(AiPolicies\.Admin, policy => policy\.RequireAuthenticatedUser\(\)\s*\.RequireRole\("SystemAdmin"\)/);
  assert.match(program, /--migrate-only/);
  assert.equal((program.match(/AllowAnonymous\(\)/g) ?? []).length, 2, 'Only /health/live and /health/ready are open.');
  const endpoints = read('services/ai-service/Ai.API/AiEndpoints.cs');
  assert.equal((endpoints.match(/AllowAnonymous\(\)/g) ?? []).length, 1, 'Only the internal group, which checks the service key itself.');
  assert.match(endpoints, /MapGroup\(InternalPrefix\)\.AllowAnonymous\(\)[\s\S]*?if \(!isInternalCall\(context\.HttpContext\.Request\)\) return Results\.Unauthorized\(\);/);
  assert.match(endpoints, /InternalPrefix = "\/internal\/ai\/v1"/);
  assert.match(endpoints, /Ai\.CallerMissing/);
  assert.equal([...endpoints.matchAll(/\bapp\.Map(Get|Post|Put|Delete)\(/g)].length, 0, 'Every endpoint hangs off a protected group.');
});

test('provider keys are stored encrypted and never leave the service', () => {
  const contracts = read('services/ai-service/Ai.Application/AiContracts.cs');
  assert.match(contracts, /record ProviderResponse\([^)]*bool HasApiKey[^)]*\)/);
  assert.doesNotMatch(contracts.match(/record ProviderResponse\([^)]*\)/)[0], /string\?? ApiKey/);
  assert.match(read('services/ai-service/Ai.Application/ApiKeyProtector.cs'), /AesGcm/);
  assert.match(read('docker-compose.ai.yml'), /AI_KEY_ENCRYPTION_KEY: \$\{AI_KEY_ENCRYPTION_KEY:\?/);
});

test('no service keeps a prompt or calls a model itself: the content service asks through the shared client', () => {
  const api = 'services/content-service/Content.API/';
  assert.equal(existsSync(new URL(`${api}AnthropicQuestionDrafter.cs`, root)), false, 'The direct Claude call is gone (ADR-005).');
  const program = read(`${api}Program.cs`);
  assert.match(program, /AddAiClient\(builder\.Configuration, "content"\)/);
  assert.match(program, /AddScoped<IQuestionDrafter, AiQuestionDrafter>\(\)/);
  const drafter = read(`${api}AiQuestionDrafter.cs`);
  assert.match(drafter, /UseKey = "content\.question-draft"/);
  assert.doesNotMatch(drafter, /HttpClient|api\.anthropic\.com|x-api-key|soru taslağı yaz/, 'No provider address, key or prompt text in the service.');
  assert.doesNotMatch(read('services/content-service/Content.Application/AiDrafts.cs'), /class AiOptions|ApiKey/);
  for (const file of ['docker-compose.content.yml', 'docker-compose.content.production.yml']) {
    assert.doesNotMatch(read(file), /Content__Ai__|CONTENT_AI_/, `${file}: the content service holds no provider key.`);
    assert.match(read(file), /Services__AiService: \$\{AI_SERVICE_URL:-\}/);
  }
  // Provider hosts appear only in ai-service's adapters (and the panel's address hints).
  const offenders = [];
  const walk = dir => {
    for (const entry of readdirSync(new URL(dir, root), { withFileTypes: true })) {
      if (entry.name === 'bin' || entry.name === 'obj' || entry.name === 'ai-service') continue;
      const path = `${dir}${entry.name}`;
      if (entry.isDirectory()) walk(`${path}/`);
      else if (entry.name.endsWith('.cs') && /api\.anthropic\.com|api\.openai\.com|generativelanguage\.googleapis\.com/.test(read(path))) offenders.push(path);
    }
  };
  walk('services/'); walk('shared/');
  assert.deepEqual(offenders, [], 'Only ai-service talks to a model provider.');
});

test('the first use and its prompt are seeded as data, with the paths its owner relies on', () => {
  const uses = JSON.parse(read('services/ai-service/Ai.Infrastructure/Seed/uses.json'));
  const draft = uses.find(use => use.key === 'content.question-draft');
  assert.equal(draft.ownerService, 'content');
  assert.equal(draft.dataClass, 'D0');
  assert.deepEqual(draft.ownerPaths, ['questions', 'questions[].stem']);
  for (const variable of ['count', 'type_name', 'place', 'notes', 'format']) assert.match(draft.userTemplate, new RegExp(`\\{${variable}\\}`));
  const drafter = read('services/content-service/Content.API/AiQuestionDrafter.cs');
  for (const variable of ['count', 'type_name', 'place', 'notes', 'format']) assert.match(drafter, new RegExp(`\\["${variable}"\\]`));
  assert.match(drafter, /RequiredPaths = \["questions", "questions\[\]\.stem"\]/);
});

test('the AI service runs from its own overlays: development always, production where its database is configured', () => {
  for (const file of ['docker-compose.yml', 'docker-compose.production.yml', 'docker-compose.staging.yml'])
    assert.doesNotMatch(read(file), /ai-service|Ai__Enabled/, `${file}: the AI service stays in its own overlay.`);

  const overlay = read('docker-compose.ai.yml');
  assert.match(overlay, /ai-migrations:[\s\S]*?command: \["--migrate-only"\]/);
  assert.match(overlay, /ai-service:[\s\S]*?ai-migrations:\s*\n\s+condition: service_completed_successfully/);
  assert.match(overlay, /POSTGRES_PASSWORD: \$\{AI_DB_PASSWORD:\?/, 'The AI database has its own required password.');
  assert.match(overlay, /INTERNAL_SERVICE_API_KEY: \$\{INTERNAL_SERVICE_API_KEY:\?/);
  assert.match(overlay, /Ai__MonthlyApiBudget: \$\{AI_MONTHLY_API_BUDGET:-10000\}/, 'Decision 09.12.2026: 10.000 TL a month for cloud APIs.');
  assert.match(overlay, /Ai__Enabled=true/);
  assert.match(overlay, /ReverseProxy__Clusters__ai-cluster__Destinations__destination1__Address=http:\/\/ai-service:8080/);
  assert.match(overlay, /127\.0\.0\.1:\$\{AI_PORT:-5015\}:8080/);

  // Production (release preparation; the release itself waits for the owner's approval, docs/AI_RELEASE_RUNBOOK.md).
  const production = read('docker-compose.ai.production.yml');
  assert.match(production, /ai-migrations:[\s\S]*?command: \["--migrate-only"\]/);
  for (const key of ['AI_CONNECTION_STRING', 'AI_KEY_ENCRYPTION_KEY', 'INTERNAL_SERVICE_API_KEY', 'RABBITMQ_DEFAULT_USER'])
    assert.match(production, new RegExp(`${key}: \\$\\{${key}:\\?`), `${key} is required in production.`);
  assert.match(production, /image: \$\{PRODUCTION_IMAGE_REPOSITORY:\?[^}]*\}\/ai-service:\$\{AI_SERVICE_TAG:-\$\{RELEASE_TAG:\?/);
  assert.match(production, /Ai__Enabled: "true"/);
  assert.doesNotMatch(production, /ports:/, 'Not published on the host.');
  assert.doesNotMatch(production, /content-service:|learning-service:/, 'Callers get the address from their own overlays (AI_SERVICE_URL).');
  const pull = read('infrastructure/scripts/pull-release-images.sh');
  assert.match(pull, /if grep -q '\^AI_CONNECTION_STRING=' \.env; then[\s\S]*?AI_KEY_ENCRYPTION_KEY[\s\S]*?services="\$services ai-service"[\s\S]*?-f docker-compose\.ai\.production\.yml/);
  assert.match(read('.github/workflows/production-images.yml'), /name: ai-service, context: \., dockerfile: services\/ai-service\/Dockerfile/);
  const runbook = read('docs/AI_RELEASE_RUNBOOK.md');
  for (const word of ['AI_KEY_ENCRYPTION_KEY', 'ai-migrations', 'AI_SERVICE_URL', 'Geri alma']) assert.ok(runbook.includes(word), `The runbook covers ${word}.`);
});

test('CI builds, tests and checks the migrations of the AI service', () => {
  const ci = read('.github/workflows/ci.yml');
  assert.match(ci, /- name: ai\s*\n\s*project: services\/ai-service\/Ai\.API\/Ai\.API\.csproj/);
  assert.match(ci, /dotnet test tests\/Integration\/Ai\.IntegrationTests\/Ai\.IntegrationTests\.csproj/);
  assert.match(ci, /--project services\/ai-service\/Ai\.Infrastructure\/Ai\.Infrastructure\.csproj/);
  assert.match(ci, /dockerfile: services\/ai-service\/Dockerfile/);
  assert.match(ci, /node --test tests\/E2E\/ai-service-wiring\.contract\.test\.mjs/);
  assert.match(ci, /needs: \[[^\]]*\bai-tests\b[^\]]*\]/);
});

test('the panel has the Yapay Zekâ section: prompts for editors, the rest for the system admin', () => {
  const routes = read('clients/admin-panel/src/app/features/ai/ai.routes.ts');
  assert.match(routes, /path: 'kullanim-alanlari'[^\n]*permissions: AI_PROMPT_PERMISSIONS/);
  for (const path of ['modeller', 'kullanim']) assert.match(routes, new RegExp(`path: '${path}'[^\\n]*permission: ADMIN_PERMISSIONS\\.aiManage, role: 'SystemAdmin'`));
  assert.match(read('clients/admin-panel/src/app/features/dashboard/dashboard.routes.ts'), /path: 'yapay-zeka',\s*\n\s*loadChildren/);
  assert.match(read('clients/admin-panel/src/app/features/dashboard/layout/sidebar/sidebar.ts'), /label: 'Yapay Zekâ'/);
  const permissions = read('shared/EduPlatform.Shared.Contracts/PlatformPermissions.cs');
  for (const name of ['Manage', 'Prompts', 'Usage', 'Conversations']) {
    assert.match(permissions, new RegExp(`"Permissions\\.Ai\\.${name}"`));
    assert.match(read('clients/admin-panel/src/app/core/auth/permissions.ts'), new RegExp(`'Permissions\\.Ai\\.${name}'`));
  }
  // The panel never holds a prompt or a provider key of its own.
  for (const file of readdirSync(new URL('clients/admin-panel/src/app/features/ai/', root)).filter(name => name.endsWith('.ts') && !name.endsWith('.spec.ts')))
    assert.doesNotMatch(read(`clients/admin-panel/src/app/features/ai/${file}`), /#[0-9a-fA-F]{6}\b/, `${file}: no fixed colours (design rules).`);
});

test('A2: jobs, the evaluation gate and the verifiers are part of the one door', () => {
  const endpoints = read('services/ai-service/Ai.API/AiEndpoints.cs');
  // Publishing is open to editors only through the gate; the admin alone imports, cancels jobs and changes settings.
  assert.match(endpoints, /prompts\.MapPost\("\/uses\/\{id:guid\}\/prompts\/\{version:int\}\/publish"[\s\S]*?EnsureMayPublishAsync\(id, version, AiAccess\.IsAdmin\(user\)/);
  assert.match(endpoints, /prompts\.MapPut\("\/uses\/\{id:guid\}\/prompts\/draft"[\s\S]*?EnsureMayEditAsync/);
  for (const route of ['admin.MapPost("/uses/import"', 'admin.MapPut("/settings"', 'admin.MapPost("/jobs/{id:guid}/cancel"'])
    assert.ok(endpoints.includes(route), `${route} belongs to the system admin.`);
  for (const route of ['services.MapPost("/jobs"', 'services.MapGet("/jobs/{id:guid}"', 'services.MapPost("/verify/blind-solve"', 'services.MapPost("/verify/grounding"',
    'services.MapPost("/uses/{useKey}/estimate"'])
    assert.ok(endpoints.includes(route), `${route} is on the internal API.`);
  assert.match(endpoints, /Results\.Accepted\(/);

  // The event says who and what, never the answer.
  const events = read('shared/EduPlatform.Shared.Contracts/Events/AiEvents.cs');
  assert.match(events, /record AiJobCompletedV1\(Guid JobId, string CallerService, string UseKey, string\? CorrelationId, DateTimeOffset FinishedAt\)/);
  assert.match(events, /record AiJobFailedV1\(/);
  assert.match(read('services/ai-service/Ai.API/Program.cs'), /AddHostedService<AiJobWorker>\(\)/);

  // The verifiers are ordinary uses: their prompts are data, and the solver is never shown the key.
  const uses = JSON.parse(read('services/ai-service/Ai.Infrastructure/Seed/uses.json'));
  for (const key of ['ai.verify.blind-solve', 'ai.verify.grounding']) assert.equal(uses.find(use => use.key === key)?.ownerService, 'ai');
  assert.match(read('services/ai-service/Ai.Application/AiVerifiers.cs'), /new \{ id = question\.Id, stem = question\.Stem, choices = Lettered\(question\.Choices\) \}/);

  const routes = read('clients/admin-panel/src/app/features/ai/ai.routes.ts');
  assert.match(routes, /path: 'isler'[^\n]*permission: ADMIN_PERMISSIONS\.aiManage, role: 'SystemAdmin'/);
});

test('A3: workers sit behind ai-service on the GPU server, reachable only over the tunnel', () => {
  const endpoints = read('services/ai-service/Ai.API/AiEndpoints.cs');
  for (const route of ['services.MapPost("/embeddings"', 'services.MapPost("/search"', 'services.MapPut("/index/documents/{documentId}"', 'services.MapPost("/convert"',
    'services.MapPost("/speech"', 'services.MapPost("/moderate"', 'admin.MapGet("/workers"'])
    assert.ok(endpoints.includes(route), `${route} is missing.`);

  // Only ai-service knows the workers' addresses; no other service or compose file points at them.
  const overlay = read('docker-compose.ai.yml');
  for (const name of ['Search', 'Convert', 'Speech']) assert.match(overlay, new RegExp(`Ai__Workers__${name}: \\$\\{AI_WORKER_${name.toUpperCase()}_URL:-\\}`));
  for (const file of readdirSync(new URL('.', root)).filter(name => /^docker-compose.*\.yml$/.test(name) && !name.startsWith('docker-compose.ai.')))
    assert.doesNotMatch(read(file), /AI_WORKER_|Ai__Workers__/, `${file}: workers are ai-service's alone.`);

  // The GPU stack publishes every port on the WireGuard address only, and the model asks for a key.
  const gpu = read('infrastructure/gpu/docker-compose.gpu.yml');
  const ports = [...gpu.matchAll(/^\s+- "([^"]+)"\s*$/gm)].map(match => match[1]).filter(value => /:\d+:\d+$/.test(value));
  assert.equal(ports.length, 4);
  for (const port of ports) assert.match(port, /^\$\{GPU_WG_ADDRESS[^}]*\}:\d+:\d+$/, `${port}: bound to the tunnel address.`);
  assert.doesNotMatch(gpu, /network_mode: host/);
  assert.match(gpu, /--api-key \$\{VLLM_API_KEY:\?/);
  assert.match(gpu, /image: nvcr\.io\/nvidia\/vllm:/, 'GB10 needs NVIDIA\'s own vLLM image.');
  for (const worker of ['arama', 'donusum', 'ses']) {
    assert.ok(existsSync(new URL(`services/ai-service/workers/${worker}/Dockerfile`, root)));
    assert.doesNotMatch(read(`services/ai-service/workers/${worker}/Dockerfile`), /--host", "127\.0\.0\.1"/);
  }

  // Moderation never leaves our own server: the request is pinned to the local route in code, and the seed says so too.
  assert.match(read('services/ai-service/Ai.Application/AiModeration.cs'), /RouteMode\.Local, null, DataClass\.D2/);
  const moderation = JSON.parse(read('services/ai-service/Ai.Infrastructure/Seed/uses.json')).find(use => use.key === 'ai.moderation');
  assert.deepEqual([moderation.dataClass, moderation.defaultRoute], ['D2', 'Local']);
  assert.match(read('docs/AI_GPU_SERVER_KURULUM.md'), /PersistentKeepalive = 25/);
});

test('the studio offers the route and an estimate, lesson pages reach the index, and a prompt may vary by model', () => {
  const drafter = read('services/content-service/Content.API/AiQuestionDrafter.cs');
  assert.match(drafter, /ai\.EstimateAsync\(UseKey/);
  assert.match(read('services/content-service/Content.API/ContentEndpoints.cs'), /studio\.MapGet\("\/ai\/question-drafts\/estimate"/);
  const page = read('clients/admin-panel/src/app/features/content-studio/content-new.page.ts');
  for (const option of ['value="Local"', 'value="Api"', 'value="Auto"']) assert.ok(page.includes(option));

  // The index follows published platform lesson pages only; questions and their answers never go in.
  const sync = read('services/content-service/Content.API/SearchIndexSync.cs');
  assert.match(sync, /item\.Type == ContentType\.Lesson && item\.PublishedVersionNo != null && !item\.IsRetired/);
  assert.match(sync, /library\.OwnerType == LibraryOwnerType\.Platform/);
  assert.match(read('services/content-service/Content.API/Program.cs'), /GetValue\("Content:SearchIndex:Enabled", false\)\) builder\.Services\.AddHostedService<SearchIndexWorker>\(\)/);
  assert.match(read('services/content-service/Content.Domain/Bodies/SearchText.cs'), /if \(RichText\.Str\(block, "type"\) == "text"\) Blocks\(/, 'Only the page\'s own text blocks.');

  assert.match(read('services/ai-service/Ai.Domain/AiUse.cs'), /public \(string SystemText, string UserTemplate\) TextFor\(Guid modelId\)/);
  assert.match(read('services/ai-service/Ai.API/AiEndpoints.cs'), /prompts\.MapGet\("\/uses\/\{id:guid\}\/models"/);
});

test('A4: a student\'s words stay on our server unless three switches agree, are masked for editors, logged when read and erased with the account', () => {
  const service = read('services/ai-service/Ai.Application/AiConversations.cs');
  // The three switches: the deployment (legal package), then the institution's setting or the platform's.
  assert.match(service, /if \(!options\.PersonalDataToCloud\) return false;\s*\n\s*if \(institutionId is \{ \} id\) return \(await store\.InstitutionAsync\(id, cancellationToken\)\)\?\.StudentTextToCloud \?\? false;/);
  assert.match(read('services/ai-service/Ai.Application/CompletionEngine.cs'), /options\.PersonalDataToCloud && \(call\?\.PersonalDataToCloud \?\? true\)/, 'A call can narrow the switch, never widen it.');
  // Local gets the words as they are; a cloud model only the masked text.
  assert.match(service, /Build\(false, RouteMode\.Local\)[\s\S]*?new CompletionOptions\(PersonalDataToCloud: false,/);
  assert.match(service, /Build\(true, RouteMode\.Api\)[\s\S]*?new CompletionOptions\(PersonalDataToCloud: true,/);
  // An editor reads the masked text; every look is logged before the words are returned.
  assert.match(service, /viewer\.IsAdmin \? message\.Text : message\.MaskedText/);
  assert.match(service, /"conversation\.view"[\s\S]*?await store\.SaveAsync\(cancellationToken\);\s*\n\s*return new ConversationDetail/);
  // What is kept for the evaluation set has no end date: the masked words only, never a stopped message.
  const sample = service.slice(service.indexOf('public async Task<ConversationSample> SampleAsync'), service.indexOf('// ----- Keeping and deleting -----'));
  assert.match(sample, /variables\["message"\] = chosen\.MaskedText;/);
  assert.match(sample, /History\(\[[^\n]*\], masked: true\)/);
  assert.match(sample, /Any\(Stopping\.Contains\)\)\s*\n\s*throw/);
  assert.doesNotMatch(sample, /SubjectUserId|InstitutionId|\.Text\b/);
  // The alert e-mail never carries the student's words.
  assert.doesNotMatch(service.slice(service.indexOf('public async Task<int> MailAlertsAsync(CancellationToken'), service.indexOf('// ----- Settings -----')), /\.Text\b|MaskedText/);

  const endpoints = read('services/ai-service/Ai.API/AiEndpoints.cs');
  for (const route of ['admin.MapPut("/retention"', 'admin.MapGet("/access-log"', 'admin.MapPut("/conversation-settings"', 'admin.MapPut("/institutions/{institutionId:guid}"'])
    assert.ok(endpoints.includes(route), `${route} belongs to the system admin.`);
  for (const route of ['prompts.MapGet("/conversations"', 'prompts.MapPost("/retention/postpone"', 'prompts.MapPost("/alerts/{id:guid}/review"',
    'services.MapPost("/conversations"', 'services.MapPost("/conversations/{id:guid}/messages"'])
    assert.ok(endpoints.includes(route), `${route} is missing.`);

  // The erasure chain: ai-service answers, Identity waits for it where it runs, and the deletion switch is not consulted.
  const messaging = read('services/ai-service/Ai.API/AiJobWorker.cs');
  assert.match(messaging, /class AiErasureExecutionConsumer[\s\S]*?conversations\.EraseSubjectAsync\(/);
  assert.match(messaging, /ServiceName = "Ai"/);
  const erase = service.slice(service.indexOf('public async Task<int> EraseSubjectAsync'), service.indexOf('private async Task<AiSettings> TrackedSettingsAsync'));
  assert.doesNotMatch(erase, /RetentionEnabled|DeleteAfter/);
  assert.match(read('services/identity-service/Identity.Application/DataSubjectRequests/DataSubjectRequestUseCases.cs'), /\.Concat\(aiEnabled \? \["Ai"\] : Array\.Empty<string>\(\)\)/);
  for (const file of ['docker-compose.ai.yml', 'docker-compose.ai.production.yml']) assert.match(read(file), /identity-service:\n    environment:\n      (- )?Ai__Enabled/);

  // Staff e-mails are laid out and sent by notification-service on its own queue.
  assert.match(read('services/notification-service/Notification.API/Messaging/NotificationReceiveEndpoints.cs'), /new\("platform-staff-email", typeof\(PlatformStaffEmailConsumer\)\)/);
  const tutor = JSON.parse(read('services/ai-service/Ai.Infrastructure/Seed/uses.json')).find(use => use.key === 'learning.tutor');
  assert.deepEqual([tutor.ownerService, tutor.dataClass, tutor.defaultRoute], ['learning', 'D2', 'Local']);
  assert.match(read('clients/admin-panel/src/app/features/ai/ai.routes.ts'), /path: 'konusmalar'[^\n]*permissions: AI_PROMPT_PERMISSIONS/);
});
