import { test } from 'node:test';
import assert from 'node:assert/strict';
import { execFile } from 'node:child_process';
import { mkdir, mkdtemp, readdir, readFile, rm, stat, writeFile } from 'node:fs/promises';
import { join } from 'node:path';
import { tmpdir } from 'node:os';
import { fileURLToPath } from 'node:url';
import { promisify } from 'node:util';

const run = promisify(execFile);
const root = fileURLToPath(new URL('../../../', import.meta.url));
const script = join(root, 'infrastructure/backup/eduivme-db-backup-metrics.sh');
const read = path => readFile(join(root, path), 'utf8');

test('a failed backup keeps the last good time, size and count and reports the failure', async () => {
  const dir = await mkdtemp(join(tmpdir(), 'eduivme-backup-metrics-'));
  try {
    const backups = join(dir, 'backups'), metrics = join(dir, 'metrics');
    await mkdir(join(backups, 'daily', '2026-12-16'), { recursive: true });
    await writeFile(join(backups, 'daily', '2026-12-16', 'identity_db.dump'), 'x'.repeat(5000));
    const publish = result => run('bash', [script, 'postgres'], { env: { PATH: process.env.PATH, BACKUP_DIR: backups, BACKUP_METRICS_DIR: metrics, SERVICE_RESULT: result } });
    const value = (text, name) => text.match(new RegExp(`^eduivme_backup_${name}\\{container="postgres"\\} (\\d+)$`, 'm'))?.[1];
    const file = join(metrics, 'eduivme_backup_postgres.prom');

    await publish('exit-code');
    const never = await readFile(file, 'utf8');
    assert.equal(value(never, 'last_result'), '0');
    assert.equal(value(never, 'last_success_timestamp_seconds'), undefined, 'no success is invented');

    await writeFile(join(backups, 'last-status'), 'ok 2026-12-16 13\n');
    await publish('success');
    const good = await readFile(file, 'utf8');
    assert.equal(value(good, 'last_result'), '1');
    assert.equal(value(good, 'databases'), '13');
    assert.ok(Number(value(good, 'last_size_bytes')) >= 5000);
    assert.equal((await stat(file)).mode & 0o444, 0o444, 'node-exporter runs as another user');

    // A killed run leaves the old "ok" in last-status; systemd's result decides.
    await publish('timeout');
    const bad = await readFile(file, 'utf8');
    assert.equal(value(bad, 'last_result'), '0');
    for (const name of ['last_success_timestamp_seconds', 'last_size_bytes', 'databases']) assert.equal(value(bad, name), value(good, name));
    assert.deepEqual(await readdir(metrics), ['eduivme_backup_postgres.prom'], 'no temporary file is left');
  } finally { await rm(dir, { recursive: true, force: true }); }
});

test('the Telegram bot has no host rights and its request starts only the fixed backup', async () => {
  const compose = (await read('docker-compose.observability.production.yml')).replace(/\r\n/g, '\n');
  const bot = compose.slice(compose.indexOf('\n  telegram-bot:'));
  assert.match(bot, /user: "65534:65534"/);
  assert.match(bot, /read_only: true/);
  assert.match(bot, /cap_drop: \[ALL\]/);
  assert.doesNotMatch(bot, /docker\.sock|ports:|privileged: true|\/var\/backups/);
  const unit = await read('infrastructure/systemd/eduivme-telegram-backup.service');
  assert.deepEqual(unit.match(/^Exec\w+=.*$/gm).map(line => line.trim()), [
    'ExecStart=/usr/bin/rm -rf -- /var/lib/eduivme-telegram/backup-request',
    'ExecStart=/usr/bin/systemctl start --no-block eduivme-db-backup@postgres.service'
  ]);
  assert.match(await read('infrastructure/systemd/eduivme-db-backup@.service'), /^ExecStopPost=-.*eduivme-db-backup-metrics\.sh %i/m);
});
