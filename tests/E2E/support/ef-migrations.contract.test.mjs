import { test } from 'node:test';
import assert from 'node:assert/strict';
import { readdirSync, readFileSync, statSync } from 'node:fs';
import { join } from 'node:path';

// EF Core finds a migration by its [Migration] attribute, which sits either in the migration's Designer file or on the
// class itself. A file with neither compiles and is silently skipped: its table is never created (this is how
// identity."IdempotencyRecords" went missing in production). Every migration file must carry one of the two.
const root = new URL('../../../services/', import.meta.url).pathname;

function migrationFolders(dir, found = []) {
  for (const name of readdirSync(dir)) {
    if (name === 'bin' || name === 'obj' || name === 'node_modules') continue;
    const path = join(dir, name);
    if (!statSync(path).isDirectory()) continue;
    if (name === 'Migrations') found.push(path);
    migrationFolders(path, found);
  }
  return found;
}

test('every EF migration file is one EF will run', () => {
  const folders = migrationFolders(root);
  assert.ok(folders.length >= 10, `expected the services' Migrations folders, found ${folders.length}`);
  const skipped = [];
  for (const folder of folders) {
    const files = readdirSync(folder).filter(name => name.endsWith('.cs'));
    for (const name of files) {
      if (name.endsWith('.Designer.cs') || name.endsWith('Snapshot.cs') || !/^\d{14}_/.test(name)) continue;
      const designer = name.replace(/\.cs$/, '.Designer.cs');
      const marked = (file) => /\[Migration\("\d{14}_[A-Za-z0-9_]+"\)\]/.test(readFileSync(join(folder, file), 'utf8'));
      if (!(files.includes(designer) && marked(designer)) && !marked(name)) skipped.push(join(folder, name).slice(root.length));
    }
  }
  assert.deepEqual(skipped, [], 'migration files without a [Migration] attribute are never applied');
});
