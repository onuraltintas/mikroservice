import test from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import { spawnSync } from 'node:child_process';

// Runs deploy.sh and rehearse.sh with stand-ins for docker, node and curl: no server, no database.
const script = name => fs.readFileSync(new URL(`./${name}`, import.meta.url), 'utf8').replaceAll('\r\n', '\n');
const shell = process.env.TEST_SH ?? 'sh';

const docker = `#!/bin/sh
echo "$*" >> calls.log
case "$*" in
 'inspect --format {{.State.Running}}'*) cat running ;;
 'inspect --format {{range .NetworkSettings'*) echo 127.0.0.1 ;;
 'inspect --format {{range .Config.Env}}'*) echo SECRET=1 ;;
 'inspect --format {{.Config.Image}}'*) echo image ;;
 'stop '*) echo false > running ;;
 'start '*) echo true > running ;;
 'ps '*) echo 'a|b|c' ;;
 'run '*) echo '{"Programs":20,"Days":560,"Slots":3570}' ;;
 *' psql '*'-c SELECT datname'*) : ;;
 *' psql '*) sql=$(cat); echo "sql:$sql" >> calls.log
  if [ "$sql" = "$SIGNAL_AT" ]; then kill -"$SIGNAL" "$PPID"; fi
  if [ "$sql" = "$FAIL_AT" ]; then exit 3; fi
  echo ok ;;
 *) cat > /dev/null 2>&1 < /dev/null; echo ok ;;
esac
`;
const files = ['apply.sql', 'rollback.sql', 'verify.sql', 'snapshot.sql', 'inventory-all.sql', 'inventory-protected.sql', 'snapshot.json',
  'programs.json', 'rules.mjs', 'verify-release.mjs'];

function directory() {
  const dir = fs.mkdtempSync(path.join(os.tmpdir(), 'programs-v7-deploy-'));
  fs.mkdirSync(path.join(dir, 'bin'));
  const stub = (name, text) => fs.writeFileSync(path.join(dir, 'bin', name), text, { mode: 0o755 });
  stub('docker', docker);
  stub('node', '#!/bin/sh\necho "node $*" >> calls.log\n');
  stub('curl', '#!/bin/sh\nexit 0\n');
  for (const name of files) fs.writeFileSync(path.join(dir, name), name);
  for (const name of ['deploy.sh', 'rehearse.sh']) fs.writeFileSync(path.join(dir, name), script(name));
  fs.writeFileSync(path.join(dir, 'running'), 'true\n');
  const run = (name, env = {}) => {
    fs.writeFileSync(path.join(dir, 'calls.log'), '');
    const result = spawnSync(shell, ['-c', `PATH="$PWD/bin:$PATH"; export PATH; exec ${shell} ./${name}`],
      { cwd: dir, encoding: 'utf8', timeout: 60000, env: { ...process.env, RELEASE_DIR: '.', CHECK_DATABASE: 'check', SIGNAL_AT: '-', SIGNAL: 'TERM', FAIL_AT: '-', ...env } });
    return { ...result, calls: fs.readFileSync(path.join(dir, 'calls.log'), 'utf8'), running: fs.readFileSync(path.join(dir, 'running'), 'utf8').trim(),
      secrets: fs.existsSync(path.join(dir, 'audit.env')) };
  };
  return { dir, run, write: (name, text) => fs.writeFileSync(path.join(dir, name), text), remove: () => fs.rmSync(dir, { recursive: true, force: true }) };
}
function withRelease(check) {
  const release = directory();
  try {
    const rehearsal = release.run('rehearse.sh');
    assert.equal(rehearsal.status, 0, rehearsal.stderr);
    check(release, rehearsal);
  } finally { release.remove(); }
}

test('a rehearsed release is applied and the API runs again', () => withRelease((release, rehearsal) => {
  assert.match(rehearsal.calls, /node .*verify-release\.mjs .*snapshot\.json .*rehearsal-after\.json/);
  const result = release.run('deploy.sh');
  assert.equal(result.status, 0, result.stderr);
  assert.match(result.stdout, /PASS/);
  assert.ok(!result.calls.includes('sql:rollback.sql'));
  assert.equal(result.running, 'true');
  assert.ok(!result.secrets);
}));

test('files that differ from the rehearsed ones never stop the API', () => {
  for (const name of ['apply.sql', 'rollback.sql', 'snapshot.json']) withRelease(release => {
    release.write(name, 'changed after the rehearsal');
    const result = release.run('deploy.sh');
    assert.notEqual(result.status, 0, name);
    assert.doesNotMatch(result.calls, /^stop /m, name);
  });
});

test('a failed new rehearsal withdraws the previous evidence', () => withRelease(release => {
  const rehearsal = release.run('rehearse.sh', { FAIL_AT: 'verify.sql' });
  assert.notEqual(rehearsal.status, 0);
  assert.match(rehearsal.calls, /dropdb/);
  const result = release.run('deploy.sh');
  assert.notEqual(result.status, 0);
  assert.doesNotMatch(result.calls, /^stop /m);
}));

test('a dropped connection during apply does not leave the release half done', () => withRelease(release => {
  const result = release.run('deploy.sh', { SIGNAL: 'HUP', SIGNAL_AT: 'apply.sql' });
  assert.equal(result.status, 0, result.stderr);
  assert.match(result.calls, /sql:verify\.sql/);
  assert.equal(result.running, 'true');
}));

test('a termination after apply rolls back and restarts the API', () => {
  for (const at of ['apply.sql', 'verify.sql']) withRelease(release => {
    const result = release.run('deploy.sh', { SIGNAL: 'TERM', SIGNAL_AT: at });
    // During apply the signal is ignored, so the release simply completes.
    if (at === 'apply.sql') assert.equal(result.status, 0, result.stderr);
    else { assert.notEqual(result.status, 0); assert.match(result.calls, /sql:rollback\.sql/); }
    assert.equal(result.running, 'true', at);
    assert.ok(!result.secrets, at);
  });
});

test('a refused apply restarts the API without a rollback; a failed check rolls back', () => withRelease(release => {
  const refused = release.run('deploy.sh', { FAIL_AT: 'apply.sql' });
  assert.notEqual(refused.status, 0);
  assert.ok(!refused.calls.includes('sql:rollback.sql'));
  assert.equal(refused.running, 'true');
  const failed = release.run('deploy.sh', { FAIL_AT: 'verify.sql' });
  assert.notEqual(failed.status, 0);
  assert.match(failed.calls, /sql:rollback\.sql/);
  assert.equal(failed.running, 'true');
}));

test('an interrupted rehearsal drops the copy of the live data', () => withRelease(release => {
  for (const SIGNAL of ['HUP', 'TERM']) {
    const result = release.run('rehearse.sh', { SIGNAL, SIGNAL_AT: 'verify.sql' });
    assert.notEqual(result.status, 0);
    assert.match(result.calls, /dropdb/);
  }
}));
