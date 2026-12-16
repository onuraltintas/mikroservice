import test from 'node:test';
import assert from 'node:assert/strict';
import { readdirSync, readFileSync, statSync } from 'node:fs';
import { join } from 'node:path';
import { fileURLToPath } from 'node:url';

// 16.12.2026: an icon a template names but app/icons.ts does not register throws at render time and leaves the page blank
// ("Unable to resolve icon 'tags'" emptied the Giderler table). Every literal icon name in the web app must be registered.
const app = fileURLToPath(new URL('../../clients/site-management/src/app/', import.meta.url));
const read = file => readFileSync(file, 'utf8').replace(/\r\n/g, '\n');

const kebab = name => name.replace(/([a-z0-9])([A-Z])/g, '$1-$2').replace(/([A-Z])([A-Z][a-z])/g, '$1-$2').replace(/([a-z])(\d)/, '$1-$2').toLowerCase();

const registered = new Set([...read(join(app, 'icons.ts')).matchAll(/\bLucide([A-Z][A-Za-z0-9]*)\b/g)]
  .map(m => m[1]).filter(name => name !== 'Icons').map(kebab));

const files = dir => readdirSync(dir).flatMap(entry => {
  const path = join(dir, entry);
  return statSync(path).isDirectory() ? files(path) : path.endsWith('.ts') && !path.endsWith('icons.ts') ? [path] : [];
});

test('every icon the Site Takip web app names is registered', () => {
  assert.ok(registered.has('pencil') && registered.has('triangle-exclamation-point') && registered.has('grid-3x3'), 'icons.ts is read');
  const missing = [];
  for (const file of files(app)) {
    const text = read(file);
    const names = [
      ...[...text.matchAll(/\blucideIcon="([a-z0-9-]+)"/g)].map(m => m[1]),
      // [lucideIcon]="cond ? 'a' : 'b'" and icon="name" inputs of the page header, stat cards and empty states
      ...[...text.matchAll(/\[lucideIcon\]="([^"]*)"/g)].flatMap(m => [...m[1].matchAll(/[?:]\s*'([a-z0-9-]+)'/g)].map(x => x[1])),
      ...[...text.matchAll(/\bicon="([a-z0-9-]+)"/g)].map(m => m[1]),
    ];
    for (const name of names) if (!registered.has(name)) missing.push(`${file.slice(app.length)}: ${name}`);
  }
  assert.deepEqual(missing, [], 'Register these in clients/site-management/src/app/icons.ts or use a registered icon.');
});
