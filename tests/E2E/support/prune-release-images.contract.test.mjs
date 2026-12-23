import { test } from 'node:test';
import assert from 'node:assert/strict';
import { execFile } from 'node:child_process';
import { chmod, mkdir, mkdtemp, readFile, writeFile } from 'node:fs/promises';
import { delimiter, join } from 'node:path';
import { tmpdir } from 'node:os';
import { fileURLToPath } from 'node:url';
import { promisify } from 'node:util';

// 23.12.2026: nightly image cleanup on the server. The old `docker image prune -af` removed rollback images
// (13.11.2026), so this one keeps images in use, the versions .env names, newer pulls and two older versions.
const run = promisify(execFile);
const root = fileURLToPath(new URL('../../../', import.meta.url));
const script = join(root, 'infrastructure/scripts/prune-release-images.sh');
const repo = 'ghcr.io/onuraltintas/eduivme';

// images: [name, tag, created]; used: images of all containers; running: of running ones (default: used).
// The fake docker logs every rmi.
async function sandbox({ env, images, used, running = used }) {
  const dir = await mkdtemp(join(tmpdir(), 'eduivme-prune-'));
  const bin = join(dir, 'bin'); await mkdir(bin);
  const app = join(dir, 'app'); await mkdir(app);
  await writeFile(join(app, '.env'), env);
  const list = images.map(([name, tag]) => `${name.includes('/') ? name : `${repo}/${name}`}:${tag}`);
  await writeFile(join(dir, 'images.txt'), list.join('\n') + '\n');
  await writeFile(join(dir, 'used.txt'), used.join('\n') + '\n');
  await writeFile(join(dir, 'running.txt'), running.join('\n') + '\n');
  await writeFile(join(dir, 'created.txt'), images.map(([n, t, c], i) => `${list[i]} ${c}`).join('\n') + '\n');
  const log = join(dir, 'rmi.txt'); await writeFile(log, '');
  await writeFile(join(bin, 'docker'), `#!/usr/bin/env bash
set -euo pipefail
case "$1" in
  ps) if [ "$2" = -a ]; then cat "${dir}/used.txt"; else cat "${dir}/running.txt"; fi ;;
  images) cat "${dir}/images.txt" ;;
  image) [ "$2" = inspect ] && awk -v i="$5" '$1 == i { print $2 }' "${dir}/created.txt"; [ "$2" = prune ] && true ;;
  rmi) grep -qxF "$2" "${dir}/used.txt" && { echo "image is being used" >&2; exit 1; }; echo "$2" >> "${log}" ;;
  *) echo "unexpected docker $*" >&2; exit 2 ;;
esac
`);
  await chmod(join(bin, 'docker'), 0o755);
  const prune = (...args) => run('bash', [script, ...args], { env: { PATH: `${bin}${delimiter}${process.env.PATH}`, EDUIVME_DIR: app } });
  const removed = async () => (await readFile(log, 'utf8')).split('\n').filter(Boolean).map((i) => i.replace(`${repo}/`, ''));
  return { prune, removed };
}

const day = (d) => `2026-12-${String(d).padStart(2, '0')}T10:00:00Z`;
const env = `PRODUCTION_IMAGE_REPOSITORY=${repo}\nRELEASE_TAG=r01\nIDENTITY_SERVICE_TAG=i05\n`;
const identity = [1, 2, 3, 4, 5, 6].map((d) => ['identity-service', `i0${d}`, day(d)]);

test('keeps the running version, the version .env names, two older versions and newer pulls', async () => {
  const box = await sandbox({ env, images: identity, used: [`${repo}/identity-service:i05`] });
  const { stdout } = await box.prune();
  assert.deepEqual((await box.removed()).sort(), ['identity-service:i01', 'identity-service:i02']);
  assert.match(stdout, /kept 4, removed 2, failed 0/);
});

test('protects a version .env names before any container runs it', async () => {
  // i06 is pulled and written to .env, but the container still runs i04: two versions before i04 stay.
  const box = await sandbox({ env: env.replace('i05', 'i06'), images: identity, used: [`${repo}/identity-service:i04`] });
  await box.prune();
  assert.deepEqual((await box.removed()).sort(), ['identity-service:i01']);
});

test('keeps every version a container uses, a stopped migrator included', async () => {
  const images = [...identity, ['site-service', 's01', day(1)], ['site-service', 's02', day(2)], ['site-service', 's03', day(3)],
    ['site-service', 's04', day(4)], ['site-service', 's05', day(5)]];
  const used = [`${repo}/identity-service:i05`, `${repo}/site-service:s05`, `${repo}/site-service:s01`];
  const running = used.filter((i) => !i.endsWith(':s01'));
  const box = await sandbox({ env: env + 'SITE_SERVICE_TAG=s05\n', images, used, running });
  await box.prune();
  const removed = await box.removed();
  assert.ok(!removed.includes('site-service:s01'), 'the stopped container still uses s01');
  assert.deepEqual(removed.filter((i) => i.startsWith('site-service')), ['site-service:s02']);
});

test('falls back to RELEASE_TAG when an image has no tag of its own', async () => {
  const images = [1, 2, 3, 4].map((d) => ['payment-service', `r0${d}`, day(d)]);
  const box = await sandbox({ env: env.replace('RELEASE_TAG=r01', 'RELEASE_TAG=r04'), images, used: [] });
  await box.prune();
  assert.deepEqual(await box.removed(), ['payment-service:r01']);
});

test('skips an image with no container and no version named in .env', async () => {
  const images = [1, 2, 3, 4].map((d) => ['ai-service', `a0${d}`, day(d)]);
  const box = await sandbox({ env, images, used: [] });
  const { stdout } = await box.prune();
  assert.deepEqual(await box.removed(), []);
  assert.match(stdout, /SKIP ai-service/);
});

test('never touches images of other repositories', async () => {
  const images = [...identity, ['postgres', '16', day(1)], ['ghcr.io/other/identity-service', 'x1', day(1)]];
  const box = await sandbox({ env, images, used: [`${repo}/identity-service:i05`] });
  await box.prune();
  assert.ok((await box.removed()).every((i) => i.startsWith('identity-service:')));
});

test('a dry run removes nothing and lists what it would remove', async () => {
  const box = await sandbox({ env, images: identity, used: [`${repo}/identity-service:i05`] });
  const { stdout } = await box.prune('--dry-run');
  assert.deepEqual(await box.removed(), []);
  assert.match(stdout, /WOULD REMOVE .*identity-service:i01/);
  assert.match(stdout, /DRY RUN: kept 4, removed 2/);
});

test('stops when .env has no ghcr repository', async () => {
  const box = await sandbox({ env: 'RELEASE_TAG=r01\n', images: identity, used: [] });
  await assert.rejects(box.prune(), (error) => error.code === 3);
  assert.deepEqual(await box.removed(), []);
});

test('the cron entry runs the script from the server checkout every night', async () => {
  const cron = await readFile(join(root, 'infrastructure/scripts/eduivme-image-prune.cron'), 'utf8');
  assert.match(cron, /^\d+ \d+ \* \* \* root \/opt\/eduivme\/infrastructure\/scripts\/prune-release-images\.sh /m);
  assert.doesNotMatch(cron, /^[^#]*docker image prune -a/m, 'the unsafe prune of 13.11.2026 must not come back');
});
