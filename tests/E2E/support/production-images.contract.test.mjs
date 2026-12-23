import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync, readdirSync } from 'node:fs';

// Decision 30.10.2026: production images are built by GitHub Actions and pushed to GHCR; the server only pulls them.
// The image workflow must build exactly the images the production stack runs, from the same Dockerfiles.
const root = new URL('../../../', import.meta.url);
const read = file => readFileSync(new URL(file, root), 'utf8');
const workflow = read('.github/workflows/production-images.yml');
const pullScript = read('infrastructure/scripts/pull-release-images.sh');

// Every compose service whose image is ${PRODUCTION_IMAGE_REPOSITORY}/<name> and that has a build section.
function composeBuilds(...files) {
  const builds = new Map();
  for (const file of files) {
    const blocks = read(file).split(/\n(?=  [a-z0-9-]+:\s*\n)/);
    for (const block of blocks) {
      const image = /image:\s*\$\{PRODUCTION_IMAGE_REPOSITORY[^}]*\}\/([a-z0-9-]+):/.exec(block);
      const context = /\n\s+build:\s*\n\s+context:\s*(\S+)\s*\n\s+dockerfile:\s*(\S+)(?:\s*\n\s+target:\s*(\S+))?/.exec(block);
      if (image && context) builds.set(image[1], { context: context[1].replace(/^\.\/?$/, '.'), dockerfile: context[2], target: context[3] ?? null });
    }
  }
  return builds;
}

function workflowImages() {
  return [...workflow.matchAll(/-\s*\{\s*name:\s*([a-z0-9-]+),\s*context:\s*([^\s,]+),\s*dockerfile:\s*([^\s,}]+)(?:,\s*target:\s*([^\s,}]+))?/g)]
    .map(match => ({ name: match[1], context: match[2].replace(/^\.\/?$/, '.'), dockerfile: match[3], target: match[4] ?? null }));
}

test('the image workflow builds every production image from the compose Dockerfile and context', () => {
  const compose = composeBuilds('docker-compose.yml', 'docker-compose.production.yml', 'docker-compose.curriculum.production.yml', 'docker-compose.billing.production.yml',
    'docker-compose.course-management.production.yml', 'docker-compose.payment.production.yml', 'docker-compose.site-management.production.yml',
    'docker-compose.content.production.yml', 'docker-compose.learning.production.yml', 'docker-compose.ai.production.yml');
  const images = workflowImages();
  assert.deepEqual(images.map(image => image.name).sort(), [
    'admin-panel', 'ai-service', 'api-gateway', 'billing-service', 'coaching-service', 'content-service', 'content-worker', 'course-management-service', 'curriculum-service', 'identity-service',
    'learning-service', 'maxkampus', 'maxogren', 'notification-service', 'payment-service', 'site-management-service', 'site-management-web', 'site-service', 'speed-reading-frontend',
    'speed-reading-service', 'staff-portal']);
  for (const image of images) {
    assert.ok(compose.has(image.name), `${image.name} is not built by the production compose files`);
    assert.deepEqual({ context: image.context, dockerfile: image.dockerfile, target: image.target }, compose.get(image.name), image.name);
  }
});

test('images are built only for checked commits on main and tagged with the 7-character commit id', () => {
  assert.match(workflow, /workflow_run:\s*\n\s*workflows:\s*\[\s*"EduPlatform CI"\s*\]/);
  assert.match(workflow, /branches:\s*\[\s*main\s*\]/);
  assert.match(workflow, /"\$RUN_CONCLUSION" = "success" \] && \[ "\$RUN_EVENT" = "push" \]/);
  assert.match(workflow, /needs: gate\s*\n\s*if: needs\.gate\.outputs\.build == 'true'/);
  assert.match(workflow, /packages:\s*write/);
  assert.match(workflow, /ghcr\.io/);
  assert.match(workflow, /cut -c1-7|::7\}|substring\(.*7\)/);
  assert.match(workflow, /RELEASE_TAG=/, 'the speed reading frontend needs its RELEASE_TAG build argument');
});

// Decision 16.11.2026: a merged pull request does not wait for the second CI run on main.
test('a merge is built right away only when it holds exactly the files a green pull request run checked', () => {
  assert.match(workflow, /\n  push:\s*\n\s*branches:\s*\[\s*main\s*\]/);
  const gate = workflow.slice(workflow.indexOf('\n  gate:\n'), workflow.indexOf('\n  build:\n'));
  assert.match(gate, /\.parents\[1\]\.sha/, 'the pull request head is the second parent of the merge');
  assert.match(gate, /"\$merged_tree" = "\$head_tree"/, 'same files as the checked head');
  assert.match(gate, /event=pull_request&status=success/);
  assert.match(gate, /select\(\.name == "EduPlatform CI"\)/);
  assert.match(gate, /push\) build=\$checked ;;/);
  assert.match(gate, /\[ "\$checked" = "false" \]; then build=true/, 'the run after CI on main builds only what the merge run left out');
  assert.match(workflow, /actions:\s*read/);
});

test('the server pull script fetches the same images, never builds and refuses an incomplete set', () => {
  for (const image of workflowImages()) assert.match(pullScript, new RegExp(`\\b${image.name}\\b`), image.name);
  assert.match(pullScript, /docker compose[^\n]*pull/);
  assert.doesNotMatch(pullScript, /\bbuild\b/);
  assert.match(pullScript, /set -eu/);
});

// Decision 23.12.2026: the server runs images from different commits, so each image has its own tag variable
// (identity-service -> IDENTITY_SERVICE_TAG) that falls back to RELEASE_TAG. The pull script sets those variables to
// the pulled commit, otherwise a tag left in .env would win and the old image would be pulled again.
test('every production image has its own tag variable that falls back to RELEASE_TAG', () => {
  const files = readdirSync(new URL('.', root)).filter(name => /^docker-compose\..*production.*\.yml$/.test(name));
  let count = 0;
  for (const file of files) {
    for (const [, name, value] of read(file).matchAll(/image:\s*\$\{PRODUCTION_IMAGE_REPOSITORY[^}]*\}\/([a-z0-9-]+):([^\r\n]+)/g)) {
      const variable = `${name.toUpperCase().replace(/-/g, '_')}_TAG`;
      assert.equal(value, `\${${variable}:-\${RELEASE_TAG:?RELEASE_TAG must be set for production}}`, `${file}: ${name}`);
      count++;
    }
  }
  assert.ok(count >= 30, `found ${count} production images`);
  assert.match(pullScript, /tr 'a-z-' 'A-Z_'\)_TAG=\$tag/, 'the pull script overrides each pulled image\'s variable');
  assert.match(pullScript, /env \$tags docker compose[^\n]*\$overlays pull --quiet \$services/);
});
