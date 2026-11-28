// 28.11.2026: "+90 505 …" typed in the admin panel became tel:+9090505… and broke the call link on onalsitetakip.com.
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { fileURLToPath } from 'node:url';
import { dirname, join } from 'node:path';

const root = join(dirname(fileURLToPath(import.meta.url)), '..', '..');
const src = readFileSync(join(root, 'clients/site-management/src/app/core/company.service.ts'), 'utf8');
const body = src.slice(src.indexOf('export function trNumber'));
const js = body.replace('export function trNumber(value?: string | null): string', 'function trNumber(value)')
  .replace(/const international =/, 'const international =').replace(/let d =/, 'let d =');
const trNumber = new Function(`${js}; return trNumber;`)();

for (const [input, expected] of [
  ['0505 707 20 05', '905057072005'],
  ['505 707 20 05', '905057072005'],
  ['+90 505 707 20 05', '905057072005'],
  ['0090 505 707 20 05', '905057072005'],
  ['905057072005', '905057072005'],
  ['0 (354) 212 00 00', '903542120000'],
  ['+44 20 7946 0000', '442079460000'],
  ['', '']
]) test(`${input || '(boş)'} → ${expected || '(boş)'}`, () => assert.equal(trNumber(input), expected));

test('the call and WhatsApp links use the helpers', () => {
  for (const f of ['features/public/contact.page.ts', 'layout/public-layout.component.ts']) {
    const t = readFileSync(join(root, 'clients/site-management/src/app', f), 'utf8');
    assert.ok(!t.includes("'https://wa.me/' + c.whatsApp"), f);
    assert.ok(t.includes('company.whatsApp(c.whatsApp)'), f);
  }
});
