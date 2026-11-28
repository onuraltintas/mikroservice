import test from 'node:test';
import assert from 'node:assert/strict';
import { createHash } from 'node:crypto';
import { existsSync, readFileSync } from 'node:fs';

// OnAl Site Takip (onalsitetakip.com, 28.11.2026): the service, its web app and its edge run only where
// docker-compose.site-management.production.yml is used. These checks keep the pieces in step.
const root = new URL('../../', import.meta.url);
const read = file => readFileSync(new URL(file, root), 'utf8').replace(/\r\n/g, '\n');
const exists = file => existsSync(new URL(file, root));

test('the gateway routes Site Takip only when switched on and opens only CMS and public pages', () => {
  const routing = read('services/api-gateway/Configuration/OptionalProductRouting.cs');
  assert.match(routing, /new\("SiteManagement:Enabled", "site-management-cluster", "\/api\/site-management"\)/);
  assert.match(routing, /Products = \[[^\]]*SiteManagement[^\]]*\]/);
  const proxy = JSON.parse(read('services/api-gateway/appsettings.json')).ReverseProxy;
  const routes = Object.entries(proxy.Routes).filter(([, route]) => route.ClusterId === 'site-management-cluster');
  const anonymous = routes.filter(([, route]) => route.AuthorizationPolicy === 'Anonymous').map(([, route]) => route.Match.Path).sort();
  assert.deepEqual(anonymous, [
    '/api/site-management/v1/cms/{**catch-all}',
    '/api/site-management/v1/public/{**catch-all}',
  ]);
  assert.ok(routes.some(([, route]) => route.Match.Path === '/api/site-management/{**catch-all}' && !route.AuthorizationPolicy),
    'Everything else needs a signed-in user.');
});

test('the production overlay runs migrations first, keeps the key ring and never publishes a port', () => {
  const overlay = read('docker-compose.site-management.production.yml');
  const block = name => overlay.split(/\n(?=  [a-z0-9-]+:\n)/).find(part => part.startsWith(`  ${name}:\n`)) ?? '';
  const service = block('site-management-service');
  assert.match(block('site-management-migrations'), /command: \["--migrate-only"\]/);
  assert.match(service, /site-management-migrations:\n\s+condition: service_completed_successfully/);
  assert.match(service, /ASPNETCORE_ENVIRONMENT: Production/);
  // Card-payment and push secrets are encrypted with Data Protection: the key ring must survive restarts.
  assert.match(service, /DataProtection__KeysPath: \/var\/lib\/eduplatform\/data-protection-keys/);
  assert.match(service, /DataProtection__CertificatePath: \/run\/secrets\/eduplatform-dataprotection\.pfx/);
  assert.match(service, /- site_management_data_protection:\/var\/lib\/eduplatform\/data-protection-keys/);
  assert.match(service, /SITE_MANAGEMENT_CONNECTION_STRING: \$\{SITE_MANAGEMENT_CONNECTION_STRING:\?/);
  assert.match(service, /INTERNAL_SERVICE_API_KEY: \$\{INTERNAL_SERVICE_API_KEY:\?/);
  assert.match(service, /SiteManagement__WebBaseUrl: \$\{SITE_MANAGEMENT_PUBLIC_URL:-https:\/\/onalsitetakip\.com\}/);
  assert.match(block('identity-service'), /SiteManagement__InternalBaseUrl: http:\/\/site-management-service:8080/);
  assert.match(block('api-gateway'), /SiteManagement__Enabled: "true"/);
  // SMS goes out only when switched on, and then only Site Takip's texts (other products' opt-ins stay suppressed).
  const notification = block('notification-service');
  assert.match(notification, /TextMessaging__Enabled: \$\{TEXT_MESSAGING_ENABLED:-false\}/);
  assert.match(notification, /TextMessaging__Consumers__0: SiteManagementText/);
  assert.doesNotMatch(overlay, /\n\s+ports:/, 'Only the edge is reachable from outside.');
  assert.doesNotMatch(read('docker-compose.production.yml'), /site-management/, 'Production runs Site Takip only through its overlay.');
});

test('the service image runs as the app user and owns its attachment and key directories', () => {
  const dockerfile = read('services/site-management-service/Dockerfile');
  assert.match(dockerfile, /mkdir -p \/var\/lib\/site-management\/attachments \/var\/lib\/eduplatform\/data-protection-keys/);
  assert.match(dockerfile, /chown -R app:app \/var\/lib\/site-management \/var\/lib\/eduplatform/);
  assert.match(dockerfile, /\nUSER app\n/);
});

test('onalsitetakip.com sends /api to the gateway and everything else to the web app', () => {
  const caddy = read('infrastructure/caddy/Caddyfile.production.litespeed');
  assert.match(caddy, /www\.onalsitetakip\.com:80 \{\n\tredir https:\/\/onalsitetakip\.com\{uri\} 301\n\}/);
  const site = /\nonalsitetakip\.com:80 \{\n([\s\S]*?)\n\}\n/.exec(caddy)?.[1] ?? '';
  assert.match(site, /@api path \/api\/\*\n\t\treverse_proxy @api api-gateway:8080/);
  assert.match(site, /Strict-Transport-Security/);
  assert.match(site, /\n\t\treverse_proxy site-management-web:8080\n\t\}$/);
});

test('the web image allows only its own scripts: the theme line in index.html matches the CSP hash', () => {
  const index = read('clients/site-management/src/index.html');
  const inline = [...index.matchAll(/<script>([\s\S]*?)<\/script>/g)].map(match => match[1]);
  assert.equal(inline.length, 1, 'index.html has one inline script (the theme line).');
  const hash = createHash('sha256').update(inline[0]).digest('base64');
  const headers = read('clients/site-management/deploy/nginx-security-headers.conf');
  assert.ok(headers.includes(`'sha256-${hash}'`), `CSP must allow the theme script by its hash sha256-${hash}`);
  assert.doesNotMatch(headers, /script-src[^;]*'unsafe-inline'/);
  const nginx = read('clients/site-management/deploy/nginx.conf');
  assert.match(nginx, /try_files \$uri \$uri\/index\.html \/index\.csr\.html;/);
  assert.match(nginx, /location = \/health\/live/);
  assert.match(read('clients/site-management/Dockerfile'), /FROM nginxinc\/nginx-unprivileged/);
});

test('CI builds, tests and checks Site Takip', () => {
  const workflow = read('.github/workflows/ci.yml');
  assert.match(workflow, /- name: site-management\s+project: services\/site-management-service\/SiteManagement\.API\/SiteManagement\.API\.csproj/);
  assert.match(workflow, /dotnet test tests\/Unit\/SiteManagement\.Application\.UnitTests\/SiteManagement\.Application\.UnitTests\.csproj/);
  assert.match(workflow, /dotnet test tests\/Integration\/SiteManagement\.IntegrationTests\/SiteManagement\.IntegrationTests\.csproj/);
  assert.match(workflow, /has-pending-model-changes \\\s+--project services\/site-management-service\/SiteManagement\.Infrastructure\/SiteManagement\.Infrastructure\.csproj/);
  assert.match(workflow, /- name: site-management-service\s+context: \.\s+dockerfile: services\/site-management-service\/Dockerfile/);
  assert.match(workflow, /- name: site-management-web\s+context: clients\s+dockerfile: clients\/site-management\/Dockerfile/);
  assert.match(workflow, /Validate the Site Takip production overlay/);
  assert.match(workflow, /working-directory: clients\/site-management-mobile[\s\S]*?flutter analyze --no-fatal-infos[\s\S]*?flutter test/);
  assert.match(workflow, /node --test tests\/E2E\/site-takip-wiring\.contract\.test\.mjs/);
});

test('SMS: the Netgsm sender is wired, Site Takip texts have their own queue, and the admin API is for the system admin', () => {
  const endpoints = read('services/notification-service/Notification.API/Messaging/NotificationReceiveEndpoints.cs');
  assert.match(endpoints, /new\("site-management-text", typeof\(SiteManagementTextConsumer\), SiteManagement: true\)/);
  const program = read('services/notification-service/Notification.API/Program.cs');
  assert.match(program, /AddHttpClient<[^>]*ITextMessageProvider, [^>]*NetgsmTextMessageProvider>/);
  assert.match(program, /AddHostedService<[^>]*TextMessageDeliveryWorker>/);
  const controller = read('services/notification-service/Notification.API/Controllers/TextMessagingAdminController.cs');
  assert.match(controller, /\[Route\("api\/notifications\/text-messaging"\)\]\s*\[Authorize\(Roles = "SystemAdmin"\)\]/);
  const provider = read('services/notification-service/Notification.Infrastructure/Services/NetgsmTextMessageProvider.cs');
  assert.match(provider, /"sms\/rest\/v2\/send"/);
  assert.match(provider, /new SendBody\([^)]*"0"/, 'informational messages only (iysfilter 0)');
  assert.doesNotMatch(provider, /password=|usercode=/i, 'credentials go in the Authorization header, never the address');
});

test('Push: one shared sender in the notification service; Site Takip only publishes requests for its app key', () => {
  const endpoints = read('services/notification-service/Notification.API/Messaging/NotificationReceiveEndpoints.cs');
  assert.match(endpoints, /new\("push-notification-requested", typeof\(PushNotificationRequestedConsumer\)\)/);
  const program = read('services/notification-service/Notification.API/Program.cs');
  assert.match(program, /AddHttpClient<[^>]*IPushProvider, [^>]*FcmPushProvider>/);
  assert.match(program, /AddHostedService<[^>]*PushDeliveryWorker>/);
  const controller = read('services/notification-service/Notification.API/Controllers/PushController.cs');
  assert.match(controller, /\[Route\("api\/notifications\/push"\)\]/);
  const ops = read('services/site-management-service/SiteManagement.Infrastructure/Notifications/NotificationOperations.cs');
  assert.match(ops, /PushApp = "site-takip"/);
  assert.match(ops, /PushNotificationRequestedV1/);
  assert.ok(!exists('services/site-management-service/SiteManagement.Infrastructure/SiteManagementPushOperations.cs'), 'Site Takip no longer talks to Firebase itself');
  const mobile = read('clients/site-management-mobile/lib/core/push.dart');
  assert.match(mobile, /\/api\/notifications\/push\/devices/);
  assert.match(mobile, /'site-takip'/);
});

test('Inbox: the bell reads the shared notification service with the site-takip key; Site Takip keeps no inbox table', () => {
  const endpoints = read('services/notification-service/Notification.API/Messaging/NotificationReceiveEndpoints.cs');
  assert.match(endpoints, /new\("inbox-notifications-requested", typeof\(InboxNotificationsRequestedConsumer\)\)/);
  const controller = read('services/notification-service/Notification.API/Controllers/InboxController.cs');
  assert.match(controller, /\[Route\("api\/notifications\/inbox"\)\]/);
  assert.match(controller, /\[Route\("api\/internal\/notifications\/inbox"\)\]\s*\[AllowAnonymous\]\s*\[Notification\.API\.InternalServiceKey\]/);
  const ops = read('services/site-management-service/SiteManagement.Infrastructure/Notifications/NotificationOperations.cs');
  assert.match(ops, /InboxNotificationsRequestedV1/);
  assert.doesNotMatch(read('services/site-management-service/SiteManagement.Infrastructure/SiteManagementDbContext.cs'), /UserNotifications/);
  assert.match(read('clients/site-management/src/app/core/api.service.ts'), /const INBOX = '\/api\/notifications\/inbox';[\s\S]*INBOX_APP = 'site-takip'/);
  assert.match(read('clients/site-management-mobile/lib/features/me/me_screens.dart'), /\/api\/notifications\/inbox\?app=site-takip/);
});

test('Payments: card keys and provider callbacks live in the shared payment service; Site Takip only applies its results', () => {
  const routing = read('services/api-gateway/Configuration/OptionalProductRouting.cs');
  assert.match(routing, /new\("Payments:Enabled", "payment-cluster", "\/api\/payments"\)/);
  const proxy = JSON.parse(read('services/api-gateway/appsettings.json')).ReverseProxy;
  const routes = Object.values(proxy.Routes).filter(route => route.ClusterId === 'payment-cluster');
  assert.deepEqual(routes.map(route => [route.Match.Path, route.AuthorizationPolicy]), [['/api/payments/callbacks/{**catch-all}', 'Anonymous']],
    'only the provider callbacks are public; products use the internal key');
  const program = read('services/site-management-service/SiteManagement.API/Program.cs');
  assert.match(program, /AddHttpClient<[^>]*IPaymentService, [^>]*PaymentServiceClient>/);
  assert.match(program, /AddConsumer<[^>]*PaymentCheckoutCompletedConsumer>/);
  assert.ok(!exists('services/site-management-service/SiteManagement.Infrastructure/Payments/CardGateways.cs'), 'no provider code in Site Takip');
  assert.doesNotMatch(read('services/site-management-service/SiteManagement.API/CardPaymentEndpoints.cs'), /webhooks/);
  const entity = read('services/site-management-service/SiteManagement.Domain/PaymentChannelEntities.cs');
  assert.doesNotMatch(entity, /ProtectedSecret|ProtectedSalt/, 'Site Takip keeps no provider keys');
  const overlay = read('docker-compose.site-management.production.yml');
  assert.match(overlay, /Services__PaymentService: http:\/\/payment-service:8080/);
});

test('SEO: the public pages are prerendered, listed in the site map and indexable; everything else is kept out', () => {
  const angular = JSON.parse(read('clients/site-management/angular.json')).projects['site-management'].architect.build.options;
  assert.equal(angular.outputMode, 'static');
  assert.equal(angular.server, 'src/main.server.ts');
  const serverRoutes = read('clients/site-management/src/app/app.routes.server.ts');
  const routes = read('clients/site-management/src/app/app.routes.ts');
  const sitemap = read('clients/site-management/public/sitemap.xml');
  const content = read('clients/site-management/src/app/core/public-seo.ts');
  const legal = JSON.parse(content.match(/LEGAL_DOCUMENTS = (\[[^\]]*\])/)[1].replace(/'/g, '"'));
  const pages = ['/', '/fiyatlar', '/iletisim', ...legal.map(doc => `/yasal/${doc}`)];
  assert.deepEqual([...sitemap.matchAll(/<loc>https:\/\/onalsitetakip\.com([^<]*)<\/loc>/g)].map(m => m[1]), pages, 'the site map lists exactly the public pages');
  for (const path of ['fiyatlar', 'iletisim']) {
    assert.match(serverRoutes, new RegExp(`path: '${path}', renderMode: RenderMode\\.Prerender`));
    // Since 28.11.2026 each public page writes its own tags from the admin-edited content (index: true, its own path).
    assert.match(routes, new RegExp(`path: '${path}'[\\s\\S]{0,200}?seo: \\{ own: true \\}`));
  }
  for (const [file, path] of [['landing', '/'], ['pricing', '/fiyatlar'], ['contact', '/iletisim']])
    assert.match(read(`clients/site-management/src/app/features/public/${file}.page.ts`), new RegExp(`path: '${path}', index: true`), file);
  assert.match(serverRoutes, /path: '\*\*', renderMode: RenderMode\.Client/);
  // The app shell (sign-in, panel, unknown addresses) is noindex; nginx serves it for every path that is not a page.
  assert.match(read('clients/site-management/src/index.html'), /<meta name="robots" content="noindex, nofollow" \/>/);
  assert.match(read('clients/site-management/deploy/nginx.conf'), /try_files \$uri \$uri\/index\.html \/index\.csr\.html;/);
  const robots = read('clients/site-management/public/robots.txt');
  for (const path of ['/panel', '/giris', '/kayit', '/davet/', '/api/']) assert.ok(robots.includes(`Disallow: ${path}`), path);
  assert.match(robots, /Sitemap: https:\/\/onalsitetakip\.com\/sitemap\.xml/);
  // Prerendering has no API: requests fail at once instead of hanging the build.
  assert.match(read('clients/site-management/src/app/app.config.ts'), /withInterceptors\(\[offlineWhenPrerendering, authInterceptor\]\)/);
});

test('LiteSpeed serves onalsitetakip.com through production-edge and its certificate renewal reloads LiteSpeed', () => {
  const vhost = read('infrastructure/litespeed/onalsitetakip.com.vhost.conf');
  assert.match(vhost, /vhDomain\s+onalsitetakip\.com/);
  assert.match(vhost, /vhAliases\s+www\.onalsitetakip\.com/);
  assert.match(vhost, /address\s+127\.0\.0\.1:5200/);
  assert.match(vhost, /context \/\.well-known\/acme-challenge/);
  assert.match(vhost, /\/etc\/letsencrypt\/live\/onalsitetakip\.com\/fullchain\.pem/);
  assert.doesNotMatch(vhost, /maxkampus/);
  assert.match(read('infrastructure/litespeed/eduivme-certbot-deploy-hook.sh'), /\/etc\/letsencrypt\/live\/onalsitetakip\.com\) ;;/);
});
