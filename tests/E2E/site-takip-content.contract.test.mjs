// 28.11.2026: onalsitetakip.com's texts are edited in the admin panel; the contact form has a robot check.
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { fileURLToPath } from 'node:url';
import { dirname, join } from 'node:path';

const root = join(dirname(fileURLToPath(import.meta.url)), '..', '..');
const read = p => readFileSync(join(root, p), 'utf8').replace(/\r\n/g, '\n');

test('the site and the service carry the same built-in texts', () => {
  const site = JSON.parse(read('clients/site-management/src/app/core/public-content.defaults.json'));
  const service = JSON.parse(read('services/site-management-service/SiteManagement.API/Content/public-content.defaults.json'));
  assert.deepEqual(service, site);
  assert.match(read('services/site-management-service/SiteManagement.API/SiteManagement.API.csproj'), /EmbeddedResource Include="Content\/public-content\.defaults\.json"/);
});

test('every built-in section is offered in the admin panel and served publicly', () => {
  const keys = Object.keys(JSON.parse(read('clients/site-management/src/app/core/public-content.defaults.json')));
  const endpoints = read('services/site-management-service/SiteManagement.API/PublicContentEndpoints.cs');
  for (const key of keys) assert.ok(endpoints.includes(`("${key}",`), key);
});

test('the public pages read their texts from the content service', () => {
  for (const page of ['features/public/landing.page.ts', 'features/public/pricing.page.ts', 'features/public/contact.page.ts', 'features/public/legal.page.ts', 'layout/public-layout.component.ts']) {
    const text = read(`clients/site-management/src/app/${page}`);
    assert.match(text, /ContentService/, page);
  }
  const landing = read('clients/site-management/src/app/features/public/landing.page.ts');
  assert.ok(!landing.includes('Aidattan rapora'), 'the home page text lives in the content file');
  assert.ok(!read('clients/site-management/src/app/features/public/legal.page.ts').includes('Veri sorumlusu'), 'the legal texts live in the content file');
});

test('the contact form robot check uses one action everywhere and the page may load Google reCAPTCHA', () => {
  const action = 'site_takip_contact';
  assert.ok(read('clients/site-management/src/app/features/public/contact.page.ts').includes(`'${action}'`));
  assert.ok(read('services/site-management-service/SiteManagement.API/ContactCaptcha.cs').includes(`"${action}"`));
  assert.ok(read('services/identity-service/Identity.API/Controllers/InternalCaptchaController.cs').includes(`"${action}"`));
  assert.match(read('docker-compose.production.yml'), /AuthRecaptcha__AllowedHostnames__\d+: \$\{AUTH_RECAPTCHA_ALLOWED_HOSTNAME_\d+:-onalsitetakip\.com\}/);
  const csp = read('clients/site-management/deploy/nginx-security-headers.conf');
  for (const directive of ['script-src', 'connect-src', 'frame-src'])
    assert.match(csp, new RegExp(`${directive} [^;]*https://www\\.google\\.com/recaptcha/`), directive);
});

test('the gateway limits the contact form and the account e-mails of Site Takip', () => {
  const gateway = JSON.parse(read('services/api-gateway/appsettings.json'));
  const rules = gateway.Gateway?.RateLimiting?.Rules ?? gateway.RateLimiting?.Rules ?? JSON.stringify(gateway);
  const text = JSON.stringify(rules);
  for (const path of ['/api/site-management/v1/cms/inquiries', '/api/auth/site-management/register', '/api/auth/site-management/forgot-password'])
    assert.ok(text.includes(path), path);
});

test('a contact e-mail replies to the address the service names and has no preferences link', () => {
  const contract = read('shared/EduPlatform.Shared.Contracts/Events/SiteManagementEvents.cs');
  assert.match(contract, /string\? ReplyTo = null\);/);
  const consumer = read('services/notification-service/Notification.Application/Consumers/SiteManagementEmailConsumer.cs');
  assert.match(consumer, /new EmailSender\(sender, ValidReplyTo\(message\.ReplyTo\)/);
  assert.match(consumer, /template is null \|\| preferences\.Length == 0/);
  const inquiries = read('services/site-management-service/SiteManagement.API/ContactInquiryEndpoints.cs');
  assert.match(inquiries, /PreferencesUrl: "", ReplyTo: CompanyAddress\(company\)/);
  assert.match(inquiries, /PreferencesUrl: "", ReplyTo: inquiry\.Email/);
});

test('account e-mails of Site Takip link to onalsitetakip.com (verification and password reset)', () => {
  // 07.12.2026: without this the links fell back to maxkoc.com and a new manager could not verify the e-mail.
  const compose = read('docker-compose.site-management.production.yml');
  assert.match(compose, /notification-service:\s*\n\s*environment:[\s\S]{0,400}?PublicApp__SiteManagementBaseUrl: \$\{SITE_MANAGEMENT_PUBLIC_URL:-https:\/\/onalsitetakip\.com\}/);
  const options = read('services/notification-service/Notification.Application/Configuration/PublicAppUrlOptions.cs');
  assert.match(options, /SiteManagementVerificationPath = "\/eposta-dogrula"/);
  assert.match(options, /SiteManagementResetPath = "\/sifre-yenile"/);
  const routes = read('clients/site-management/src/app/app.routes.ts');
  for (const path of ['eposta-dogrula', 'sifre-yenile']) assert.match(routes, new RegExp(`path: '${path}'`));
});
