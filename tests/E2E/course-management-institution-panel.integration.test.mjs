import { test } from 'node:test';
import assert from 'node:assert/strict';
import { createHmac, randomUUID } from 'node:crypto';
import { spawn } from 'node:child_process';
import { createServer } from 'node:net';
import { createServer as createHttpServer } from 'node:http';
import { resolve } from 'node:path';
import { fileURLToPath } from 'node:url';

// First release (19.11.2026): an institution panel only. Student portal and homework files are off by default;
// the teacher marks homework in class and sees no finance.
const root = fileURLToPath(new URL('../../', import.meta.url));
const secret = 'course-management-institution-panel-test-secret-0123456789012345';
const connectionString = process.env.COURSE_MANAGEMENT_TEST_CONNECTION_STRING;

function token(product, sub, role, extra = {}) {
  const encode = value => Buffer.from(JSON.stringify(value)).toString('base64url');
  const payload = encode({ iss: 'course-tests', aud: 'course-tests', sub, platform_product: product,
    exp: Math.floor(Date.now() / 1000) + 300, 'http://schemas.microsoft.com/ws/2008/06/identity/claims/role': role, ...extra });
  const content = `${encode({ alg: 'HS256', typ: 'JWT' })}.${payload}`;
  return `${content}.${createHmac('sha256', secret).update(content).digest('base64url')}`;
}

async function freePort() {
  const reservation = createServer();
  await new Promise(done => reservation.listen(0, '127.0.0.1', done));
  const { port } = reservation.address();
  await new Promise(done => reservation.close(done));
  return port;
}

test('institution panel: switched-off student portal and files, teacher homework marks, owner-only finance', async () => {
  assert.ok(connectionString, 'the disposable PostgreSQL connection must be configured');
  const base = `http://127.0.0.1:${await freePort()}`;
  // Stand-ins for Identity (the owner's address for support notices) and the notification service (delivery results).
  const internalKey = 'course-management-test-internal-key-0123456789';
  const deliveryCalls = [];
  // The administrators' MFA policy for Kurs Yönetimi, as Identity would answer it; the test switches it.
  let mfaMode = 'mutations';
  const stub = createHttpServer(async (request, response) => {
    let body = '';
    for await (const chunk of request) body += chunk;
    const json = body ? JSON.parse(body) : {};
    const reply = value => { response.writeHead(200, { 'Content-Type': 'application/json' }); response.end(JSON.stringify(value)); };
    if (request.headers['x-internal-service-key'] !== internalKey) { response.writeHead(401); response.end(); return; }
    if (request.url === '/api/internal/mfa-policy/course-management') return reply({ mode: mfaMode });
    if (request.url === '/api/internal/notifications/email/status') {
      deliveryCalls.push(json);
      // Every institution e-mail bounced in this test.
      return reply(json.messageIds.map(messageId => ({ messageId, status: 'Failed' })));
    }
    response.writeHead(404); response.end();
  });
  await new Promise(done => stub.listen(0, '127.0.0.1', done));
  const stubBase = `http://127.0.0.1:${stub.address().port}`;
  // No feature switches are set: the defaults are what production gets.
  const child = spawn('dotnet', [resolve(root, 'services/course-management-service/CourseManagement.API/bin/Debug/net10.0/CourseManagement.API.dll')], {
    cwd: root, stdio: process.env.COURSE_MANAGEMENT_TEST_API_LOG === '1' ? 'inherit' : 'ignore', env: { ...process.env,
      ASPNETCORE_URLS: base, ASPNETCORE_ENVIRONMENT: 'Development',
      JWT_SECRET: secret, JWT_ISSUER: 'course-tests', JWT_AUDIENCE: 'course-tests',
      CourseManagement__OutboxQueryDelaySeconds: '3600', CourseManagement__ReminderPollingSeconds: '3600',
      // E-mails go out as soon as they are found, checked every second.
      CourseManagement__Email__DelayMinutes: '0', CourseManagement__Email__PollingSeconds: '1',
      CourseManagement__Email__DeliveryCheckSeconds: '1',
      Services__IdentityService: stubBase, Services__NotificationService: stubBase, INTERNAL_SERVICE_API_KEY: internalKey,
      COURSE_MANAGEMENT_CONNECTION_STRING: connectionString,
      AllowedHosts: 'localhost;127.0.0.1;course-management-service'
    }
  });

  try {
    let ready = false;
    for (let attempt = 0; attempt < 150 && !ready; attempt++) {
      if (child.exitCode !== null) throw new Error(`API exited: ${child.exitCode}`);
      try { ready = (await fetch(`${base}/health/live`)).ok; } catch {}
      if (!ready) await new Promise(done => setTimeout(done, 100));
    }
    assert.equal(ready, true, 'API must start');

    const call = (path, bearer, method = 'GET', body) => fetch(`${base}/api/course-management/v1${path}`, {
      method, headers: { Authorization: `Bearer ${bearer}`, ...(body ? { 'Content-Type': 'application/json' } : {}) },
      body: body ? JSON.stringify(body) : undefined
    });
    const ownerId = randomUUID();
    const teacherId = randomUUID();
    const outsiderTeacherId = randomUUID();
    const owner = token('course-management', ownerId, 'CourseInstitutionOwner');
    const teacher = token('course-management', teacherId, 'Teacher');
    const outsider = token('course-management', outsiderTeacherId, 'Teacher');
    const workspaceId = randomUUID();
    const ws = `/workspaces/${workspaceId}`;

    assert.equal((await call('/workspaces', owner, 'POST', { id: workspaceId, name: 'TEST Kurs', type: 1 })).status, 201);

    // Student portal is off: its addresses answer like unknown ones and students cannot be invited.
    for (const path of ['/me/courses', '/me/lessons', '/me/attendance', '/me/makeup-credits', '/me/assignments', '/me/finance'])
      assert.equal((await call(path, owner)).status, 404, `${path} is closed without the student portal`);
    const studentInvite = await call(`${ws}/invitations`, owner, 'POST', { id: randomUUID(), targetUserId: randomUUID(), role: 1 });
    assert.equal(studentInvite.status, 400);
    assert.equal((await studentInvite.json()).code, 'Invitation.StudentPortalDisabled');

    // Teachers still join by invitation through the participation endpoints.
    const invitationId = randomUUID();
    assert.equal((await call(`${ws}/invitations`, owner, 'POST', { id: invitationId, targetUserId: teacherId, role: 2 })).status, 201);
    const accepted = await call(`/participation/invitations/${invitationId}/accept`, teacher, 'POST', { displayName: 'TEST Öğretmen' });
    assert.equal(accepted.status, 200, await accepted.clone().text());

    // maxkampus.com (19.11.2026): a teacher is invited by address; the code travels only in the e-mail link.
    const emailInviteId = randomUUID();
    const emailInvite = await call(`${ws}/teacher-email-invitations`, owner, 'POST', { id: emailInviteId, email: ' TEST-Davet@Example.com ' });
    assert.equal(emailInvite.status, 200, await emailInvite.clone().text());
    assert.deepEqual((({ email, status }) => ({ email, status }))(await emailInvite.json()), { email: 'test-davet@example.com', status: 'Pending' });
    // Sending again renews the same invitation instead of opening a second one.
    assert.equal((await call(`${ws}/teacher-email-invitations`, owner, 'POST', { id: randomUUID(), email: 'test-davet@example.com' })).status, 200);
    assert.equal((await (await call(`${ws}/teacher-email-invitations`, owner)).json()).length, 1);
    assert.equal((await call(`${ws}/teacher-email-invitations`, teacher)).status, 404, 'only the owner sees invitations');
    const unknownCode = 'a'.repeat(64);
    assert.equal((await fetch(`${base}/api/course-management/public/teacher-invitations/${unknownCode}`)).status, 404);
    assert.equal((await fetch(`${base}/api/course-management/public/teacher-invitations/kisa`)).status, 404);
    assert.equal((await call(`/me/teacher-invitations/${unknownCode}/accept`, teacher, 'POST', { displayName: 'TEST' })).status, 404);
    assert.equal((await call(`${ws}/teacher-email-invitations/${emailInviteId}/cancel`, owner, 'POST')).status, 204);
    assert.equal((await (await call(`${ws}/teacher-email-invitations`, owner)).json())[0].status, 'Cancelled');

    const courseId = randomUUID();
    const groupId = randomUUID();
    const studentA = randomUUID();
    const studentB = randomUUID();
    assert.equal((await call(`${ws}/courses`, owner, 'POST', { id: courseId, name: 'TEST Matematik', subject: 'Matematik' })).status, 201);
    for (const [id, name] of [[studentA, 'TEST Ayşe'], [studentB, 'TEST Mehmet']])
      assert.equal((await call(`${ws}/students`, owner, 'POST', { id, displayName: name, email: null, phoneNumber: null })).status, 201);
    assert.equal((await call(`${ws}/groups`, owner, 'POST', { id: groupId, courseId, teacherUserId: teacherId, name: 'TEST 8-A' })).status, 201);
    for (const id of [studentA, studentB])
      assert.equal((await call(`${ws}/groups/${groupId}/students/${id}`, owner, 'POST')).status, 201);

    // Setup guide (20.11.2026): progress read from the data, the institution's kind, invited teachers given work before
    // they accept, group edits and one-to-one teachers.
    const setup = await (await call(`${ws}/setup`, owner)).json();
    assert.deepEqual(setup.steps.map(step => step.id), ['profile', 'teachers', 'rooms', 'courses', 'students', 'fees', 'schedule', 'emails']);
    assert.equal(setup.steps.find(step => step.id === 'courses').status, 'done');
    assert.equal(setup.steps.find(step => step.id === 'students').status, 'done');
    assert.equal(setup.steps.find(step => step.id === 'profile').status, 'open');
    assert.equal((await call(`${ws}/setup`, teacher)).status, 404, 'the guide is the owner\'s');
    const profile = await call(`${ws}/profile`, owner, 'PUT', { name: 'TEST Kurs', institutionCategory: 3 });
    assert.equal(profile.status, 200, await profile.clone().text());
    assert.equal((await profile.json()).institutionCategory, 'StudyCenter');
    assert.equal((await call(`${ws}/profile`, owner, 'PUT', { name: ' ', institutionCategory: null })).status, 400);
    assert.equal((await call(`${ws}/setup`, owner, 'PUT', { skipped: ['rooms', 'bogus'], closed: false })).status, 204);
    const afterSkip = await (await call(`${ws}/setup`, owner)).json();
    assert.equal(afterSkip.steps.find(step => step.id === 'rooms').status, 'skipped');
    assert.equal(afterSkip.steps.find(step => step.id === 'profile').status, 'done');
    assert.equal(afterSkip.closed, false);

    const pendingId = randomUUID();
    const pending = await call(`${ws}/teacher-email-invitations`, owner, 'POST', { id: pendingId, email: 'test-bekleyen@example.com', displayName: 'TEST Bekleyen' });
    assert.equal(pending.status, 200, await pending.clone().text());
    assert.equal((await pending.json()).displayName, 'TEST Bekleyen');
    const pendingGroupId = randomUUID();
    const pendingGroup = await call(`${ws}/groups`, owner, 'POST', { id: pendingGroupId, courseId, teacherUserId: pendingId, name: 'TEST 8-B' });
    assert.equal(pendingGroup.status, 201, `an invited teacher can be given a group: ${await pendingGroup.clone().text()}`);
    assert.equal((await call(`${ws}/groups`, owner, 'POST', { id: randomUUID(), courseId, teacherUserId: randomUUID(), name: 'TEST yok' })).status >= 400, true,
      'a made-up teacher is refused');
    // Live test 21.11.2026: the new teacher's time off stops the change until the owner confirms.
    const dayAhead = offset => new Date(Date.now() + 3 * 3600000 + offset * 86400000).toISOString().slice(0, 10);
    assert.equal((await call(`${ws}/groups/${pendingGroupId}/students/${studentA}`, owner, 'POST')).status, 201);
    const pendingLesson = await call(`${ws}/lessons`, owner, 'POST', { id: randomUUID(), courseId, groupId: pendingGroupId, studentId: null,
      teacherUserId: pendingId, startsAt: `${dayAhead(20)}T10:00:00+03:00`, endsAt: `${dayAhead(20)}T10:45:00+03:00` });
    assert.equal(pendingLesson.status, 201, await pendingLesson.clone().text());
    const offDay = await call(`${ws}/teacher-time-off`, owner, 'POST', { id: randomUUID(), teacherUserId: teacherId,
      startsAt: `${dayAhead(20)}T09:00:00+03:00`, endsAt: `${dayAhead(20)}T12:00:00+03:00`, reason: 'TEST izin' });
    assert.equal(offDay.status, 201, await offDay.clone().text());
    const blockedChange = await call(`${ws}/groups/${pendingGroupId}`, owner, 'PUT', { name: 'TEST 8-C', teacherUserId: teacherId, moveFutureLessons: true, force: false });
    assert.equal(blockedChange.status, 409);
    assert.deepEqual((({ code, clashes, duringTimeOff }) => ({ code, clashes, duringTimeOff }))(await blockedChange.json()),
      { code: 'Group.TeacherConflict', clashes: 1, duringTimeOff: 1 });
    const renamed = await call(`${ws}/groups/${pendingGroupId}`, owner, 'PUT', { name: 'TEST 8-C', teacherUserId: teacherId, moveFutureLessons: true, force: true });
    assert.equal(renamed.status, 200, await renamed.clone().text());
    assert.equal((await renamed.clone().json()).movedLessons, 1);
    assert.equal((await call(`${ws}/groups/${pendingGroupId}/students/${studentA}`, owner, 'DELETE')).status, 204);
    assert.deepEqual((({ name, teacherUserId }) => ({ name, teacherUserId }))(await renamed.json()), { name: 'TEST 8-C', teacherUserId: teacherId });
    assert.equal((await call(`${ws}/groups/${pendingGroupId}`, teacher, 'PUT', { name: 'X', teacherUserId: null, moveFutureLessons: false, force: false })).status, 404);


    const extraGroupId = randomUUID();
    assert.equal((await call(`${ws}/groups`, owner, 'POST', { id: extraGroupId, courseId, teacherUserId: teacherId, name: 'TEST 8-D' })).status, 201);
    assert.equal((await call(`${ws}/groups/${extraGroupId}/students/${studentA}`, owner, 'POST')).status, 201);
    assert.equal((await call(`${ws}/groups/${extraGroupId}/students/${studentA}`, owner, 'DELETE')).status, 204);
    assert.equal((await call(`${ws}/groups/${extraGroupId}/students/${studentA}`, owner, 'DELETE')).status, 204, 'leaving twice is harmless');
    assert.equal((await call(`${ws}/groups/${extraGroupId}/students/${studentA}`, teacher, 'DELETE')).status, 404);

    // Finance stays with the owner.
    assert.equal((await call(`${ws}/finance/summary`, teacher)).status, 404);
    assert.equal((await call(`${ws}/finance/fee-agreements`, teacher)).status, 404);
    assert.equal((await call(`${ws}/finance/summary`, owner)).status, 200);

    // 15.12.2026 (an art and music academy): birth date, trial students and one-time fees.
    const withoutFeeBefore = (await (await call(`${ws}/setup`, owner)).json()).counts.withoutFee;
    const trialId = randomUUID();
    assert.equal((await call(`${ws}/students`, owner, 'POST', { id: trialId, displayName: 'TEST Deneme', email: null, phoneNumber: null,
      birthDate: '2099-01-01' })).status, 400, 'a birth date in the future is refused');
    const trialCreated = await call(`${ws}/students`, owner, 'POST', { id: trialId, displayName: 'TEST Deneme', email: null, phoneNumber: null,
      birthDate: '2018-05-01', isTrial: true });
    assert.equal(trialCreated.status, 201, await trialCreated.clone().text());
    assert.deepEqual((({ birthDate, isTrial }) => ({ birthDate, isTrial }))(await trialCreated.json()), { birthDate: '2018-05-01', isTrial: true });
    assert.equal((await (await call(`${ws}/setup`, owner)).json()).counts.withoutFee, withoutFeeBefore, 'a trial student needs no fee yet');
    const trials = await (await call(`${ws}/students/search?status=trial`, owner)).json();
    assert.deepEqual(trials.items.map(item => [item.displayName, item.birthDate, item.isTrial]), [['TEST Deneme', '2018-05-01', true]]);
    // An older caller that sends neither field keeps both; "kayda çevir" sends isTrial false.
    assert.equal((await call(`${ws}/students/${trialId}`, owner, 'PUT', { displayName: 'TEST Deneme', email: null, phoneNumber: null, isActive: true })).status, 200);
    const enrolled = await call(`${ws}/students/${trialId}`, owner, 'PUT', { displayName: 'TEST Deneme', email: null, phoneNumber: null,
      isActive: true, isTrial: false });
    assert.deepEqual((({ birthDate, isTrial }) => ({ birthDate, isTrial }))(await enrolled.json()), { birthDate: '2018-05-01', isTrial: false });
    assert.equal((await (await call(`${ws}/setup`, owner)).json()).counts.withoutFee, withoutFeeBefore + 1);
    const cleared = await call(`${ws}/students/${trialId}`, owner, 'PUT', { displayName: 'TEST Deneme', email: null, phoneNumber: null,
      isActive: true, clearBirthDate: true });
    assert.equal((await cleared.json()).birthDate, null);
    // A one-time fee sits beside the course's monthly fee; a second main agreement is still refused.
    const agreementBody = (model, amount) => ({ id: randomUUID(), studentId: trialId, courseId, model, amount, billingUnit: null,
      packageSessions: null, packageExpiresAt: null });
    assert.equal((await call(`${ws}/finance/fee-agreements`, owner, 'POST', agreementBody(2, 1500))).status, 201);
    const oneTime = agreementBody(5, 750);
    const oneTimeCreated = await call(`${ws}/finance/fee-agreements`, owner, 'POST', oneTime);
    assert.equal(oneTimeCreated.status, 201, await oneTimeCreated.clone().text());
    assert.equal((await oneTimeCreated.json()).model, 'OneTime');
    assert.equal((await call(`${ws}/finance/fee-agreements`, owner, 'POST', agreementBody(5, 300))).status, 201, 'several one-time fees');
    assert.equal((await call(`${ws}/finance/fee-agreements`, owner, 'POST', agreementBody(1, 9000))).status, 409);
    assert.equal((await call(`${ws}/finance/fee-agreements/${oneTime.id}/installments`, owner, 'POST', { id: randomUUID(),
      label: 'TEST Kostüm', amount: 800, dueOn: dayAhead(5) })).status, 409, 'more than the fee');
    assert.equal((await call(`${ws}/finance/fee-agreements/${oneTime.id}/installments`, owner, 'POST', { id: randomUUID(),
      label: 'TEST Kostüm', amount: 750, dueOn: dayAhead(5) })).status, 201);
    assert.equal((await call(`${ws}/finance/fee-agreements/${oneTime.id}/close`, owner, 'POST')).status, 200);
    // The counts further down are about the two group students.
    assert.equal((await call(`${ws}/students/${trialId}`, owner, 'PUT', { displayName: 'TEST Deneme', email: null, phoneNumber: null, isActive: false })).status, 200);

    // The teacher gives homework and marks it in class.
    const assignmentId = randomUUID();
    const dueAt = new Date(Date.now() + 2 * 86400000).toISOString();
    const created = await call(`${ws}/assignments`, teacher, 'POST', { id: assignmentId, courseId, groupId, studentId: null,
      title: 'TEST Sayfa 40–45', instructions: null, dueAt });
    assert.equal(created.status, 201, await created.clone().text());
    const completions = `${ws}/assignments/${assignmentId}/completions`;
    const initial = await (await call(completions, teacher)).json();
    assert.deepEqual(initial.map(item => item.completion), ['NotMarked', 'NotMarked']);

    const marked = await call(completions, teacher, 'PUT', { items: [
      { studentId: studentA, completion: 1, note: null },
      { studentId: studentB, completion: 3, note: '  defter evde kalmış ' }
    ] });
    assert.equal(marked.status, 200, await marked.clone().text());
    const byStudent = Object.fromEntries((await marked.json()).map(item => [item.studentId, item]));
    assert.equal(byStudent[studentA].completion, 'Done');
    assert.equal(byStudent[studentB].completion, 'NotDone');
    assert.equal(byStudent[studentB].note, 'defter evde kalmış');
    assert.ok(byStudent[studentB].markedAt);

    // 18.12.2026: a score and feedback are given without a student submission and show with the marks.
    const gradeA = `${ws}/assignments/${assignmentId}/submissions/${studentA}/grade`;
    const graded = await call(gradeA, teacher, 'PUT', { score: 87.5, feedback: ' Düzenli çalışmış. ' });
    assert.equal(graded.status, 200, await graded.clone().text());
    const gradedView = await graded.json();
    assert.equal(gradedView.status, 'Reviewed');
    assert.equal(gradedView.submissionId, null);
    assert.equal((await call(gradeA, teacher, 'PUT', { score: 100.5, feedback: null })).status, 400);
    assert.equal((await call(gradeA, teacher, 'PUT', { score: 80.555, feedback: null })).status, 400);
    assert.equal((await call(gradeA, teacher, 'PUT', { score: null, feedback: ' ' })).status, 400);
    assert.equal((await call(gradeA, outsider, 'PUT', { score: 50, feedback: null })).status, 404);
    const reviewed = Object.fromEntries((await (await call(completions, teacher)).json()).map(item => [item.studentId, item]));
    assert.equal(reviewed[studentA].score, 87.5);
    assert.equal(reviewed[studentA].feedback, 'Düzenli çalışmış.');
    assert.ok(reviewed[studentA].reviewedAt);
    assert.equal(reviewed[studentB].score, null);
    assert.equal(reviewed[studentB].note, 'defter evde kalmış', 'grading another student leaves this note alone');

    assert.equal((await call(completions, owner)).status, 200, 'the owner sees the marks');
    assert.equal((await call(completions, outsider)).status, 404, 'a teacher outside the workspace sees nothing');
    assert.equal((await call(completions, teacher, 'PUT', { items: [{ studentId: randomUUID(), completion: 1 }] })).status, 404,
      'only the assignment’s students can be marked');
    assert.equal((await call(completions, teacher, 'PUT', { items: [{ studentId: studentA, completion: 7 }] })).status, 400);
    assert.equal((await call(completions, teacher, 'PUT', { items: [] })).status, 400);

    // Files are off: no upload or listing addresses.
    assert.equal((await call(`${ws}/assignments/${assignmentId}/attachments`, teacher)).status, 404);
    const features = await call('/features', teacher);
    assert.equal(features.status, 200);
    assert.deepEqual(await features.json(), { studentPortal: false, assignmentAttachments: false, announcements: false, guardianPortal: false, messaging: false, messageAttachments: false },
      'the panel learns which switched features are off and hides their buttons');
    // Announcements (18.12.2026) are off too: neither the preview nor sending answers.
    assert.equal((await call(`${ws}/announcements/audience?target=1&audience=1`, owner)).status, 404);
    assert.equal((await call(`${ws}/announcements`, owner, 'POST', { id: randomUUID(), title: 'TEST', body: 'TEST',
      target: 1, targetId: null, audience: 1 })).status, 404);
    // Guardian accounts (18.12.2026) are off too: no invitation, acceptance or guardian pages.
    assert.equal((await call(`${ws}/guardians/${randomUUID()}/invitation`, owner, 'POST', { id: randomUUID() })).status, 404);
    assert.equal((await call('/me/guardian/children', owner)).status, 404);
    assert.equal((await fetch(`${base}/api/course-management/public/guardian-invitations/${'a'.repeat(64)}`)).status, 404);
    // Messaging with guardians (veli planı Aşama 5) is off too.
    assert.equal((await call(`${ws}/conversations`, owner)).status, 404);
    assert.equal((await call('/me/guardian/conversations', owner)).status, 404);

    // Mehmet's guardian is added before e-mails are switched on: the sender runs in the background, and an e-mail it picks up
    // before the address exists is skipped ("Alıcı e-postası yok"), which made this test fail now and then (22.11.2026).
    const guardianEmail = 'veli.mehmet@example.test';
    const guardian = await call(`${ws}/students/${studentB}/guardians`, owner, 'POST', { guardianId: randomUUID(),
      displayName: 'TEST Veli', email: guardianEmail, phoneNumber: null, relationship: 1 });
    assert.equal(guardian.status, 201, await guardian.clone().text());

    // E-mails: switched off until the owner turns them on and confirms students and guardians were informed.
    const settingsPath = `${ws}/email-settings`;
    const defaults = await (await call(settingsPath, owner)).json();
    assert.equal(defaults.rules.length, 7);
    assert.ok(defaults.rules.every(rule => rule.enabled === false));
    assert.equal((await call(settingsPath, teacher)).status, 404, 'only the owner manages e-mails');
    const settings = consent => ({ rules: [
      { kind: 2, enabled: true, audience: 1, note: 'TEST Sorularınız için arayın.' },
      { kind: 7, enabled: true, audience: 1, note: null }
    ], installmentDaysBefore: 3, installmentOnDueDay: true, overdueDaysAfter: 3, sendHour: 9,
      replyToEmail: 'kurs@example.test', informedConsentConfirmed: consent });
    const noConsent = await call(settingsPath, owner, 'PUT', settings(false));
    assert.equal(noConsent.status, 400);
    assert.equal((await noConsent.json()).code, 'EmailSettings.ConsentRequired');
    const saved = await call(settingsPath, owner, 'PUT', settings(true));
    assert.equal(saved.status, 200, await saved.clone().text());
    const savedView = await saved.json();
    assert.ok(savedView.informedConsentAt);
    assert.equal(savedView.rules.find(rule => rule.kindValue === 2).note, 'TEST Sorularınız için arayın.');
    const preview = await (await call(`${ws}/email-settings/preview/HomeworkNotDone`, owner)).json();
    assert.equal(preview.institutionName, 'TEST Kurs');
    assert.equal(preview.note, 'TEST Sorularınız için arayın.');


    const waitFor = async (predicate, what) => {
      for (let attempt = 0; attempt < 60; attempt++) {
        const rows = await (await call(`${ws}/emails`, owner)).json();
        const found = rows.find(predicate);
        if (found) return found;
        await new Promise(done => setTimeout(done, 500));
      }
      assert.fail(`no e-mail record: ${what}`);
    };
    // Mehmet's homework was marked "not done" before e-mails were switched on; it is still recent, so it is told.
    const homework = await waitFor(row => row.kind === 'HomeworkNotDone' && row.studentId === studentB, 'homework');
    assert.equal(homework.status, 'Sent');
    assert.equal(homework.recipients, guardianEmail);
    assert.match(homework.subject, /TEST Mehmet/);
    // Ayşe did hers and has no guardian address: nothing is queued for her.
    assert.equal((await (await call(`${ws}/emails`, owner)).json()).some(row => row.studentId === studentA), false);

    // The guardian leaves through the signed link; a GET only shows the button.
    const encode = value => Buffer.from(value).toString('base64url');
    const sign = email => createHmac('sha256', 'course-management-development-unsubscribe-key-only')
      .update(`${workspaceId.replaceAll('-', '')}:${email}`).digest('base64url');
    const query = `w=${workspaceId.replaceAll('-', '')}&e=${encode(guardianEmail)}&t=${sign(guardianEmail)}`;
    const unsubscribeBase = `${base}/api/course-management/public/email/unsubscribe`;
    const confirmPage = await fetch(`${unsubscribeBase}?${query}`);
    assert.equal(confirmPage.status, 200);
    assert.match(await confirmPage.text(), /<form method="post">/);
    assert.match(await (await fetch(`${unsubscribeBase}?w=${workspaceId.replaceAll('-', '')}&e=${encode(guardianEmail)}&t=bad`)).text(),
      /Bağlantı geçersiz/);
    const left = await fetch(`${unsubscribeBase}?${query}`, { method: 'POST',
      headers: { 'Content-Type': 'application/x-www-form-urlencoded' }, body: 'List-Unsubscribe=One-Click' });
    assert.equal(left.status, 200);
    assert.match(await left.text(), /E-postalardan çıktınız/);

    // A payment is told only to addresses that still want e-mails: here nobody.
    const payment = await call(`${ws}/finance/payments`, owner, 'POST', { id: randomUUID(), studentId: studentB, method: 1,
      amount: 100, receivedAt: new Date().toISOString(), note: null, allocations: [] });
    assert.equal(payment.status, 201, await payment.clone().text());
    const paymentEmail = await waitFor(row => row.kind === 'PaymentReceived', 'payment');
    assert.equal(paymentEmail.status, 'Skipped');
    assert.equal(paymentEmail.skipReason, 'Alıcılar e-postalardan çıktı');

    const muted = await call(`${ws}/students/${studentB}/email-mute`, owner, 'PUT', { muted: true });
    assert.deepEqual(await muted.json(), { studentId: studentB, emailsMuted: true });
    assert.equal((await call(`${ws}/students/${studentB}/email-mute`, teacher, 'PUT', { muted: false })).status, 404);
    const testEmail = await call(`${ws}/email-settings/test`, owner, 'POST', { kind: 1, email: 'sahip@example.test' });
    assert.equal(testEmail.status, 202);

    // A series is previewed with its clashes and saved without them (19.11.2026).
    const pad = value => String(value).padStart(2, '0');
    const turkeyDay = offset => { const day = new Date(Date.now() + 3 * 3600000 + offset * 86400000);
      return `${day.getUTCFullYear()}-${pad(day.getUTCMonth() + 1)}-${pad(day.getUTCDate())}`; };
    const seriesBody = extra => ({ id: randomUUID(), courseId, groupId, studentId: null, teacherUserId: teacherId, timeZoneId: null,
      startsOn: turkeyDay(1), endsOn: turkeyDay(7), startTime: '15:00', durationMinutes: 60, daysOfWeekMask: 127, roomId: null, ...extra });
    const seriesPreview = await (await call(`${ws}/lesson-series`, owner, 'POST', seriesBody({ preview: true }))).json();
    assert.equal(seriesPreview.sessionCount, 7);
    assert.equal(seriesPreview.conflictCount, 0);
    const clash = await call(`${ws}/lessons`, owner, 'POST', { id: randomUUID(), courseId, groupId, studentId: null, teacherUserId: teacherId,
      startsAt: `${turkeyDay(2)}T15:30:00+03:00`, endsAt: `${turkeyDay(2)}T16:00:00+03:00` });
    assert.equal(clash.status, 201, await clash.clone().text());
    const clashing = await (await call(`${ws}/lesson-series`, owner, 'POST', seriesBody({ preview: true }))).json();
    assert.equal(clashing.conflictCount, 1);
    assert.deepEqual(clashing.occurrences.find(item => item.conflicts.length).conflicts, ['Lesson.TeacherConflict', 'Lesson.StudentConflict']);
    assert.equal((await call(`${ws}/lesson-series`, owner, 'POST', seriesBody({}))).status, 409, 'a clash stops a plain save');
    const savedSeries = await (await call(`${ws}/lesson-series`, owner, 'POST', seriesBody({ skipConflicts: true }))).json();
    assert.equal(savedSeries.sessionsCreated, 6);
    assert.equal(savedSeries.sessionsSkipped, 1);
    const monthly = await (await call(`${ws}/lesson-series`, owner, 'POST', seriesBody({ preview: true, startTime: '18:00',
      endsOn: turkeyDay(120), daysOfWeekMask: 1, monthlyWeekOfMonth: 1 }))).json();
    assert.ok(monthly.sessionCount >= 3 && monthly.sessionCount <= 5, 'the first Monday of about four months');

    // The first page: the owner sees money and e-mails, the teacher only their own lessons.
    const ownerOverview = await (await call(`${ws}/overview`, owner)).json();
    assert.equal(ownerOverview.role, 'Owner');
    assert.equal(ownerOverview.finance.monthCollections, 100);
    const teacherOverview = await (await call(`${ws}/overview`, teacher)).json();
    assert.equal(teacherOverview.role, 'Teacher');
    assert.equal(teacherOverview.finance, null);
    assert.equal((await call(`${ws}/overview`, outsider)).status, 404);
    const members = await (await call(`${ws}/members`, owner)).json();
    assert.equal(members.find(member => member.userId === teacherId).displayName, 'TEST Öğretmen');

    // Tahsilat lists: payments with filters, debts by state; owner only.
    const payments = await (await call(`${ws}/finance/payments?method=1&q=mehmet`, owner)).json();
    assert.equal(payments.total, 1);
    assert.equal(payments.sum, 100);
    assert.equal((await (await call(`${ws}/finance/payments?method=2`, owner)).json()).total, 0);
    assert.equal((await call(`${ws}/finance/payments`, teacher)).status, 404);
    const debts = await (await call(`${ws}/finance/installments?status=overdue`, owner)).json();
    assert.equal(debts.total, 0);
    assert.equal((await call(`${ws}/finance/installments?status=nope`, owner)).status, 400);

    // The collections report (23.12.2026): a payment reaches its course through the installment; a reversal is shown apart.
    const reportFee = { id: randomUUID(), studentId: studentB, courseId, model: 5, amount: 400, billingUnit: null, packageSessions: null, packageExpiresAt: null };
    assert.equal((await call(`${ws}/finance/fee-agreements`, owner, 'POST', reportFee)).status, 201);
    const reportDebt = randomUUID();
    assert.equal((await call(`${ws}/finance/fee-agreements/${reportFee.id}/installments`, owner, 'POST', { id: reportDebt,
      label: 'TEST Kitap', amount: 400, dueOn: turkeyDay(5) })).status, 201);
    const reportPayment = randomUUID();
    assert.equal((await call(`${ws}/finance/payments`, owner, 'POST', { id: reportPayment, studentId: studentB, method: 2, amount: 250,
      receivedAt: new Date().toISOString(), note: 'GİZLİ NOT', allocations: [{ installmentId: reportDebt, amount: 250 }] })).status, 201);
    const collectionsPath = `${ws}/finance/collections?from=${turkeyDay(-1)}&to=${turkeyDay(1)}`;
    const collectionsText = await (await call(collectionsPath, owner)).text();
    assert.doesNotMatch(collectionsText, /GİZLİ NOT/);
    const collections = JSON.parse(collectionsText);
    assert.equal(collections.total.net, 350);
    assert.deepEqual(collections.byCourse.map(item => [item.key, item.net]), [[courseId, 250], ['', 100]]);
    assert.deepEqual(collections.byMethod.map(item => [item.key, item.net]), [['BankTransfer', 250], ['Cash', 100]]);
    assert.equal(collections.payments.find(item => item.id === reportPayment).courseNames.length, 1);
    assert.equal((await call(`${ws}/finance/payments/${reportPayment}/reverse`, owner, 'POST', { id: randomUUID(),
      receivedAt: new Date().toISOString(), reason: 'TEST yanlış kayıt' })).status, 201);
    const afterReverse = await (await call(collectionsPath, owner)).json();
    assert.deepEqual([afterReverse.total.collected, afterReverse.total.reversed, afterReverse.total.net], [350, 250, 100]);
    assert.equal((await (await call(`${ws}/finance/collections?from=2020-01-01&to=2020-02-01`, owner)).json()).payments.length, 0);
    assert.equal((await call(`${ws}/finance/collections?from=2026-02-01&to=2026-01-01`, owner)).status, 400);
    assert.equal((await call(`${ws}/finance/collections?from=2020-01-01&to=2026-01-01`, owner)).status, 400);
    assert.equal((await call(collectionsPath, teacher)).status, 404);

    // Expenses and net income (23.12.2026): owner only; a monthly expense is one record a month; a deleted one leaves the report.
    const expenses = `${ws}/finance/expenses`;
    const rent = { id: randomUUID(), category: 1, amount: 40.5, spentOn: turkeyDay(0), description: 'TEST Kira', months: 3 };
    assert.equal((await call(expenses, teacher, 'POST', rent)).status, 404);
    assert.equal((await call(expenses, owner, 'POST', { ...rent, amount: 0 })).status, 400);
    assert.equal((await call(expenses, owner, 'POST', rent)).status, 201);
    assert.equal((await call(expenses, owner, 'POST', rent)).status, 200, 'a repeated request records nothing new');
    assert.equal((await call(expenses, owner, 'POST', { ...rent, amount: 41 })).status, 409);
    const listedExpenses = await (await call(`${expenses}?category=1`, owner)).json();
    assert.deepEqual([listedExpenses.total, listedExpenses.sum, listedExpenses.items[0].isMonthly], [3, 121.5, true]);
    assert.equal((await call(expenses, teacher)).status, 404);
    const profitPath = collectionsPath.replace('/collections', '/profit');
    const profit = await (await call(profitPath, owner)).json();
    assert.deepEqual([profit.income, profit.expense, profit.net], [100, 40.5, 59.5]);
    assert.deepEqual(profit.byCategory, [{ category: 'Rent', amount: 40.5 }]);
    assert.equal((await call(profitPath, teacher)).status, 404);
    assert.equal((await call(`${expenses}/${rent.id}`, owner, 'PUT', { category: 6, amount: 50, spentOn: turkeyDay(0), description: null })).status, 200);
    assert.equal((await (await call(profitPath, owner)).json()).net, 50);
    assert.equal((await (await call(`${expenses}/${rent.id}/cancel`, owner, 'POST', { withFollowing: true })).json()).cancelled, 3);
    assert.equal((await call(`${expenses}/${rent.id}/cancel`, owner, 'POST', {})).status, 404);
    assert.equal((await (await call(expenses, owner)).json()).total, 0);
    assert.equal((await (await call(profitPath, owner)).json()).net, 100);

    // Teacher pay (23.12.2026): a held lesson counts though nobody came; a percentage is of the money collected.
    const heldLesson = randomUUID();
    // A lesson can only be added ahead of time, so a one-second lesson is held here and now.
    const heldStart = new Date(Date.now() + 3000);
    const heldEnd = new Date(heldStart.getTime() + 1000);
    const payMonth = new Date(heldStart.getTime() + 3 * 3600000).toISOString().slice(0, 7);
    const held = await call(`${ws}/lessons`, owner, 'POST', { id: heldLesson, courseId, groupId, studentId: null, teacherUserId: teacherId,
      startsAt: heldStart.toISOString(), endsAt: heldEnd.toISOString() });
    assert.equal(held.status, 201, await held.clone().text());
    // The whole class in one request (24.12.2026): all of it is saved, or none of it.
    const markClass = (items, bearer = teacher) => call(`${ws}/lessons/${heldLesson}/attendance`, bearer, 'PUT', { items });
    const marks = async () => (await (await call(`${ws}/lessons?from=${new Date(heldStart.getTime() - 60000).toISOString()}&to=${new Date(heldEnd.getTime() + 60000).toISOString()}`, teacher)).json())
      .find(item => item.id === heldLesson).students.map(item => item.attendanceStatus);
    await new Promise(done => setTimeout(done, heldEnd.getTime() - Date.now() + 500));
    assert.equal((await markClass([])).status, 400);
    assert.equal((await markClass([{ studentId: studentA, status: 9 }])).status, 400);
    assert.equal((await markClass([{ studentId: studentA, status: 1 }, { studentId: studentA, status: 2 }])).status, 400);
    const withStranger = await markClass([{ studentId: studentA, status: 1 }, { studentId: randomUUID(), status: 1 }]);
    assert.deepEqual([withStranger.status, (await withStranger.json()).code], [409, 'Attendance.ParticipantsChanged']);
    assert.deepEqual(await marks(), [null, null], 'a refused class leaves nothing behind');
    assert.equal((await markClass([{ studentId: studentA, status: 1 }, { studentId: studentB, status: 2 }])).status, 204);
    assert.equal((await markClass([{ studentId: studentA, status: 2 }])).status, 204, 'one student can be corrected');
    assert.deepEqual(await marks(), ['Absent', 'Absent']);
    const completed = await call(`${ws}/lessons/${heldLesson}/complete`, teacher, 'POST');
    assert.equal(completed.status, 204, await completed.clone().text());
    assert.equal((await markClass([{ studentId: studentA, status: 1 }])).status, 409);
    const payBase = `${ws}/finance/teacher-pay`;
    const payOf = async () => {
      const response = await call(`${payBase}?month=${payMonth}`, owner);
      assert.equal(response.status, 200, await response.clone().text());
      return (await response.json()).teachers.find(item => item.teacherUserId === teacherId);
    };
    const setRule = (kind, rate, bearer = owner) => call(`${payBase}/${teacherId}/rule`, bearer, 'PUT', { kind, rate, startsOn: `${payMonth}-01` });
    assert.equal((await payOf()).earned, 0, 'no rule, no pay');
    assert.equal((await setRule(1, 400, teacher)).status, 404);
    assert.equal((await setRule(3, 101)).status, 400);
    assert.equal((await setRule(1, 400)).status, 200);
    const byLesson = await payOf();
    assert.deepEqual([byLesson.earned, byLesson.lessons.length, byLesson.lessons[0].minutes], [400, 1, 0]);
    const feePayment = randomUUID();
    assert.equal((await call(`${ws}/finance/payments`, owner, 'POST', { id: feePayment, studentId: studentB, method: 1, amount: 200,
      receivedAt: heldStart.toISOString(), note: null, allocations: [{ installmentId: reportDebt, amount: 200 }] })).status, 201);
    assert.equal((await setRule(3, 25)).status, 200, 'the same day replaces the rule');
    const byPercent = await payOf();
    assert.deepEqual([byPercent.rules.length, byPercent.lines[0].quantity, byPercent.earned], [1, 200, 50]);
    const payout = { id: randomUUID(), month: payMonth, amount: 30, paidOn: turkeyDay(0) };
    assert.equal((await call(`${payBase}/${teacherId}/payments`, teacher, 'POST', payout)).status, 404);
    assert.equal((await call(`${payBase}/${teacherId}/payments`, owner, 'POST', payout)).status, 201);
    assert.equal((await call(`${payBase}/${teacherId}/payments`, owner, 'POST', payout)).status, 200, 'a repeated request pays nothing new');
    assert.deepEqual([(await payOf()).paid, (await payOf()).remaining], [30, 20]);
    const salary = (await (await call(expenses, owner)).json()).items[0];
    assert.deepEqual([salary.category, salary.teacherName, salary.payMonth], ['Salary', 'TEST Öğretmen', `${payMonth}-01`]);
    assert.equal((await call(`${expenses}/${payout.id}`, owner, 'PUT', { category: 1, amount: 30, spentOn: turkeyDay(0), description: null })).status, 400);
    // The teacher sees their own only after the owner allows it, and never the owner's list.
    const myPay = `${ws}/me/pay?month=${payMonth}`;
    assert.equal((await call(myPay, teacher)).status, 404);
    assert.equal((await call(`${payBase}/visibility`, teacher, 'PUT', { visible: true })).status, 404);
    assert.equal((await call(`${payBase}/visibility`, owner, 'PUT', { visible: true })).status, 200);
    const ownPay = (await (await call(myPay, teacher)).json()).statement;
    assert.deepEqual([ownPay.teacherUserId, ownPay.earned, ownPay.paid], [teacherId, 50, 30]);
    assert.equal((await call(myPay, outsider)).status, 404);
    assert.equal((await call(payBase, teacher)).status, 404);
    assert.equal((await (await call('/me/memberships', teacher)).json()).find(item => item.id === workspaceId).teachersSeePay, true);
    // Put back what later steps count: the payment is reversed (its share goes too) and the payout deleted.
    assert.equal((await call(`${ws}/finance/payments/${feePayment}/reverse`, owner, 'POST', { id: randomUUID(),
      receivedAt: heldStart.toISOString(), reason: 'TEST geri alma' })).status, 201);
    assert.equal((await call(`${expenses}/${payout.id}/cancel`, owner, 'POST', {})).status, 200);
    const unpaid = await payOf();
    assert.deepEqual([unpaid.earned, unpaid.paid], [0, 0]);
    assert.equal((await call(`${payBase}/rules/${unpaid.rules[0].id}`, owner, 'DELETE')).status, 204);

    // The student list: search, filters and pages; a teacher sees no contact details or money.
    const search = (query, bearer = owner) => call(`${ws}/students/search?${query}`, bearer).then(response => response.json());
    assert.equal((await search('q=mehmet')).total, 1);
    assert.equal((await search('q=TEST%20Veli')).items[0].displayName, 'TEST Mehmet', 'guardian names are searched too');
    assert.equal((await search(`groupId=${groupId}&take=1&sort=-name`)).items[0].displayName, 'TEST Mehmet');
    assert.equal((await search(`groupId=${groupId}&take=1&skip=1&sort=-name`)).items[0].displayName, 'TEST Ayşe');
    assert.equal((await search('status=archived')).total, 1, 'TEST Deneme, archived after the one-time fee checks');
    assert.equal((await search('status=trial')).total, 0);
    const teacherView = await search('', teacher);
    assert.equal(teacherView.total, 2);
    assert.equal(teacherView.items[0].email, null);
    assert.equal(teacherView.items[0].overdueAmount, null);
    assert.equal((await call(`${ws}/students/search?take=500`, owner)).status, 400);

    // Support (user decision 19.11.2026): no owner approval; the second factor follows the administrators' MFA policy,
    // and every look and change is in the institution's support record.
    const adminId = randomUUID();
    const admin = token('coaching', adminId, 'SystemAdmin', { amr: 'mfa' });
    const adminWithoutMfa = token('coaching', adminId, 'SystemAdmin');
    const adminBase = `/admin/workspaces/${workspaceId}`;
    const listed = await (await call(`/admin/workspaces?query=TEST%20Kurs`, admin)).json();
    assert.ok(listed.items.some(item => item.id === workspaceId && item.activeStudentCount === 2 && item.teacherCount === 1));
    const summary = await (await call(adminBase, admin)).json();
    assert.equal(summary.email.switchedOn, true);
    assert.equal(summary.email.optedOutAddresses, 1);
    assert.equal((await call(`/admin/workspaces/${randomUUID()}/support/students`, admin)).status, 404, 'unknown institution');
    assert.equal((await call(`${adminBase}/support/students`, owner)).status, 403, 'only administrators');

    mfaMode = 'required';
    const blocked = await call(`${adminBase}/support/students`, adminWithoutMfa);
    assert.equal(blocked.status, 403, 'every operation asks for the second factor when the policy says so');
    assert.equal((await blocked.json()).code, 'Auth.MfaRequired');
    const students = await call(`${adminBase}/support/students`, admin);
    assert.equal(students.status, 200, 'no grant is needed');
    assert.equal((await students.json()).length, 3, 'the two group students and the archived TEST Deneme');

    mfaMode = 'mutations';
    assert.equal((await call(`${adminBase}/support/finance`, adminWithoutMfa)).status, 200, 'looking needs no second factor in "changes only"');
    const unprotectedChange = await call(`${adminBase}/support/students/${studentA}`, adminWithoutMfa, 'PUT',
      { displayName: 'TEST Ayşe Y', email: null, phoneNumber: null });
    assert.equal(unprotectedChange.status, 403, 'a change still does');

    mfaMode = 'disabled';
    assert.equal((await call(`${adminBase}/support/settings`, adminWithoutMfa)).status, 200, 'policy off: no second factor at all');
    mfaMode = 'mutations';

    const looks = (await (await call(`${ws}/support-access`, owner)).json()).logs.filter(item => !item.isChange);
    assert.deepEqual(looks.map(item => item.section).sort(), ['Finance', 'Settings', 'Students']);
    assert.equal((await call(`${ws}/support-access`, teacher)).status, 404, 'the support record is the owner\'s');

    // Delivery is read back: the stand-in says every address bounced, and the sending record shows it.
    const bounced = await waitFor(row => row.id === homework.id && row.delivery === 'Failed', 'delivery result');
    assert.equal(bounced.failedRecipientCount, 1);
    assert.ok(deliveryCalls.every(item => item.consumerType === 'CourseManagementEmailConsumer'));
    assert.equal((await (await call(adminBase, admin)).json()).email.undeliveredLast30Days, 1);

    // Corrections: no grant needed, and they tell no one.
    const lessonRules = { ...settings(true), rules: [...settings(true).rules, { kind: 5, enabled: true, audience: 3, note: null }] };
    assert.equal((await call(settingsPath, owner, 'PUT', lessonRules)).status, 200);
    const fixedStudent = await call(`${adminBase}/support/students/${studentA}`, admin, 'PUT',
      { displayName: 'TEST Ayşe Yılmaz', email: 'ayse@example.test', phoneNumber: null });
    assert.equal(fixedStudent.status, 200, await fixedStudent.clone().text());
    const supportStudents = await (await call(`${adminBase}/support/students`, admin)).json();
    const guardianRow = supportStudents.find(item => item.id === studentB).guardians[0];
    assert.equal((await call(`${adminBase}/support/guardians/${guardianRow.id}`, admin, 'PUT',
      { displayName: 'TEST Veli Mehmet', email: guardianEmail, phoneNumber: '5550000000' })).status, 200);

    const supportLesson = randomUUID();
    const ownerLesson = randomUUID();
    for (const [id, hour] of [[supportLesson, 10], [ownerLesson, 12]])
      assert.equal((await call(`${ws}/lessons`, owner, 'POST', { id, courseId, groupId, studentId: null, teacherUserId: teacherId,
        startsAt: `${turkeyDay(10)}T${hour}:00:00+03:00`, endsAt: `${turkeyDay(10)}T${hour}:45:00+03:00` })).status, 201);
    assert.equal((await (await call(`${adminBase}/support/lessons/${supportLesson}/students/${studentA}/attendance`, admin, 'PUT', { status: 2 })).json()).code,
      'Attendance.LessonNotStarted');
    const moved = await call(`${adminBase}/support/lessons/${supportLesson}/schedule`, admin, 'PUT',
      { startsAt: `${turkeyDay(10)}T16:00:00+03:00`, endsAt: `${turkeyDay(10)}T16:45:00+03:00`, roomId: null });
    assert.equal(moved.status, 200, await moved.clone().text());
    assert.equal((await (await call(`${adminBase}/support/lessons/${ownerLesson}/schedule`, admin, 'PUT',
      { startsAt: `${turkeyDay(10)}T16:15:00+03:00`, endsAt: `${turkeyDay(10)}T17:00:00+03:00`, roomId: null })).json()).code,
      'Lesson.TeacherConflict', 'support moves are checked like the institution\'s own');
    // The support move tells no one; the owner's own move is told to families (a record appears).
    const lessonMails = async () => (await (await call(`${ws}/emails?take=200`, owner)).json()).filter(row => row.kind === 'LessonChanged');
    await new Promise(done => setTimeout(done, 3000));
    assert.equal((await lessonMails()).length, 0, 'a support correction sends no lesson-change e-mail');
    assert.equal((await call(`${ws}/lessons/${ownerLesson}/schedule`, owner, 'PUT',
      { startsAt: `${turkeyDay(10)}T13:00:00+03:00`, endsAt: `${turkeyDay(10)}T13:45:00+03:00`, roomId: null })).status, 200);
    await waitFor(row => row.kind === 'LessonChanged', 'the owner\'s lesson change');

    const switched = await call(`${adminBase}/support/settings/email/LessonChanged/off`, admin, 'POST');
    assert.equal(switched.status, 200, await switched.clone().text());
    assert.equal((await (await call(settingsPath, owner)).json()).rules.find(rule => rule.kindValue === 5).enabled, false);

    const changeLog = (await (await call(`${ws}/support-access`, owner)).json()).logs.filter(item => item.isChange);
    assert.deepEqual(changeLog.map(item => item.what).sort(), ['Ders saati düzeltildi', 'E-posta bildirimi kapatıldı',
      'Veli iletişim bilgisi düzeltildi', 'Öğrenci iletişim bilgisi düzeltildi'].sort());
    const studentChange = changeLog.find(item => item.what === 'Öğrenci iletişim bilgisi düzeltildi');
    assert.equal(studentChange.target, 'TEST Ayşe Yılmaz');
    assert.equal(studentChange.after, 'ad, e-posta');
    assert.equal(changeLog.find(item => item.what === 'Ders saati düzeltildi').target, 'TEST Matematik');
    assert.equal(changeLog.find(item => item.what === 'E-posta bildirimi kapatıldı').before, 'LessonChanged');

    // Rooms and branches (21.11.2026): corrected, archived and deleted without breaking the record.
    const branchId = randomUUID();
    assert.equal((await call(`${ws}/branches`, owner, 'POST', { id: branchId, name: 'TEST Şube' })).status, 201);
    const roomId = randomUUID();
    assert.equal((await call(`${ws}/branches/${branchId}/rooms`, owner, 'POST', { id: roomId, name: 'TEST Derslik', capacity: 10 })).status, 201);
    assert.equal((await call(`${ws}/branches/${branchId}/rooms`, owner, 'POST', { id: randomUUID(), name: 'TEST Derslik 2', capacity: null })).status, 201);
    assert.equal((await call(`${ws}/branches/${branchId}`, owner, 'PUT', { name: 'TEST Şube Merkez' })).status, 200);
    assert.equal((await (await call(`${ws}/rooms/${roomId}`, owner, 'PUT', { name: 'TEST Derslik 2', capacity: 10, force: false })).json()).code,
      'Room.DuplicateName');
    const roomLesson = randomUUID();
    const roomLessonCall = await call(`${ws}/lessons`, owner, 'POST', { id: roomLesson, courseId, groupId, studentId: null, teacherUserId: teacherId,
      roomId, startsAt: `${turkeyDay(25)}T15:30:00+03:00`, endsAt: `${turkeyDay(25)}T16:00:00+03:00` });
    assert.equal(roomLessonCall.status, 201, await roomLessonCall.clone().text());
    const smaller = await call(`${ws}/rooms/${roomId}`, owner, 'PUT', { name: 'TEST Derslik A', capacity: 1, force: false });
    assert.equal(smaller.status, 409);
    assert.deepEqual(await smaller.json(), { code: 'Room.CapacityBelowLessons', lessons: 1 });
    assert.equal((await call(`${ws}/rooms/${roomId}`, owner, 'PUT', { name: 'TEST Derslik A', capacity: 1, force: true })).status, 200);
    assert.equal((await (await call(`${ws}/branches/${branchId}/archive`, owner, 'POST')).json()).code, 'Branch.HasActiveRooms');
    assert.equal((await (await call(`${ws}/branches/${branchId}`, owner, 'DELETE')).json()).code, 'Branch.HasRooms');
    const archiveAsk = await call(`${ws}/rooms/${roomId}/archive`, owner, 'POST');
    assert.deepEqual(await archiveAsk.json(), { code: 'Room.HasPlannedLessons', lessons: 1 });
    assert.equal((await call(`${ws}/rooms/${roomId}/archive?force=true`, owner, 'POST')).status, 204);
    const archivedRoom = (await (await call(`${ws}/rooms`, owner)).json()).find(item => item.id === roomId);
    assert.ok(archivedRoom.archivedAt, 'the archived room is still listed, marked');
    assert.equal((await (await call(`${ws}/lessons`, owner, 'POST', { id: randomUUID(), courseId, groupId, studentId: null, teacherUserId: teacherId,
      roomId, startsAt: `${turkeyDay(26)}T15:30:00+03:00`, endsAt: `${turkeyDay(26)}T16:00:00+03:00` })).json()).code, 'Room.Archived');
    assert.equal((await call(`${ws}/rooms/${roomId}/restore`, owner, 'POST')).status, 204);
    const deleteAsk = await call(`${ws}/rooms/${roomId}`, owner, 'DELETE');
    assert.deepEqual(await deleteAsk.json(), { code: 'Room.HasPlannedLessons', lessons: 1 });
    const deleted = await call(`${ws}/rooms/${roomId}?force=true`, owner, 'DELETE');
    assert.equal(deleted.status, 200, await deleted.clone().text());
    assert.equal((await deleted.json()).freedLessons, 1);
    const freed = (await (await call(`${ws}/lessons?from=${turkeyDay(25)}T00:00:00%2B03:00&to=${turkeyDay(26)}T00:00:00%2B03:00`, owner)).json())
      .find(item => item.id === roomLesson);
    assert.equal(freed.roomId, null, 'the lesson stays, without a room');
    assert.equal(freed.status, 'Scheduled');
    assert.equal((await call(`${ws}/branches/${branchId}`, teacher, 'DELETE')).status, 404, 'only the owner manages rooms');

    // One-to-one teachers (20.11.2026): last, so the student counts above stay as they were.
    const soloId = randomUUID();
    assert.equal((await call(`${ws}/students`, owner, 'POST', { id: soloId, displayName: 'TEST Birebir', email: null, phoneNumber: null })).status, 201);
    const teacherBefore = await (await call(`${ws}/students/search?take=50`, teacher)).json();
    assert.equal(teacherBefore.items.some(item => item.id === soloId), false);
    const solo = await call(`${ws}/students/${soloId}/one-to-one-teacher`, owner, 'PUT', { teacherUserId: teacherId });
    assert.equal(solo.status, 200, await solo.clone().text());
    const teacherAfter = await (await call(`${ws}/students/search?take=50`, teacher)).json();
    assert.equal(teacherAfter.items.find(item => item.id === soloId)?.oneToOneTeacherUserId, teacherId, 'the one-to-one teacher sees the student');
    // Homework in a one-to-one lesson (21.11.2026 live test: it answered 404 because the student has no group).
    const soloHomework = (who, id = randomUUID()) => call(`${ws}/assignments`, who, 'POST', { id, courseId, groupId: null,
      studentId: soloId, title: 'TEST birebir ödev', instructions: null, dueAt: new Date(Date.now() + 3 * 86400000).toISOString() });
    const soloByTeacher = await soloHomework(teacher);
    assert.equal(soloByTeacher.status, 201, await soloByTeacher.clone().text());
    const soloByOwnerId = randomUUID();
    assert.equal((await soloHomework(owner, soloByOwnerId)).status, 201, 'the owner gives homework to a one-to-one student');
    assert.equal((await call(`${ws}/assignments/${soloByOwnerId}/completions`, teacher)).status, 200,
      'the one-to-one teacher marks the owner’s homework too');
    assert.ok((await (await call(`${ws}/assignments?take=200`, teacher)).json()).some(item => item.id === soloByOwnerId),
      'and sees it in the list');
    assert.equal((await soloHomework(outsider)).status, 404, 'a teacher outside the workspace cannot');
    assert.equal((await call(`${ws}/students/${soloId}/one-to-one-teacher`, owner, 'PUT', { teacherUserId: pendingId })).status, 200);
    assert.equal((await call(`${ws}/students/${soloId}/one-to-one-teacher`, owner, 'PUT', { teacherUserId: randomUUID() })).status, 400);

    // Groups end and students move (23.11.2026): archive, delete, many students at once, a move in one step, a CSV group.
    const endCourse = randomUUID();
    assert.equal((await call(`${ws}/courses`, owner, 'POST', { id: endCourse, name: 'TEST Fen', subject: 'Fen' })).status, 201);
    const [oldGroup, newGroup, csvGroup] = [randomUUID(), randomUUID(), randomUUID()];
    for (const [id, name] of [[oldGroup, 'TEST Eski'], [newGroup, 'TEST Yeni'], [csvGroup, 'TEST CSV']])
      assert.equal((await call(`${ws}/groups`, owner, 'POST', { id, courseId: endCourse, teacherUserId: teacherId, name })).status, 201);
    const plan = async (groupId, day) => {
      const id = randomUUID();
      const response = await call(`${ws}/lessons`, owner, 'POST', { id, courseId: endCourse, groupId, studentId: null, teacherUserId: teacherId,
        roomId: null, startsAt: `${turkeyDay(day)}T15:30:00+03:00`, endsAt: `${turkeyDay(day)}T16:00:00+03:00` });
      assert.equal(response.status, 201, await response.clone().text());
      return id;
    };
    const [movingId, stayingId, memberId] = [randomUUID(), randomUUID(), randomUUID()];
    for (const [id, name] of [[movingId, 'TEST Taşınan'], [stayingId, 'TEST Kalan'], [memberId, 'TEST Yeni Grup Üyesi']])
      assert.equal((await call(`${ws}/students`, owner, 'POST', { id, displayName: name, email: null, phoneNumber: null })).status, 201);
    // A lesson is planned only for a group with students: each group gets one first.
    assert.equal((await call(`${ws}/groups/${oldGroup}/students/${stayingId}`, owner, 'POST')).status, 201);
    assert.equal((await call(`${ws}/groups/${newGroup}/students/${memberId}`, owner, 'POST')).status, 201);
    const oldLesson = await plan(oldGroup, 27);
    const newLesson = await plan(newGroup, 28);
    const roster = async (lessonId, day) => (await (await call(`${ws}/lessons?from=${turkeyDay(day)}T00:00:00%2B03:00&to=${turkeyDay(day + 1)}T00:00:00%2B03:00`, owner)).json())
      .find(item => item.id === lessonId).students.filter(item => item.isActive !== false).map(item => item.studentId).sort();
    const many = await call(`${ws}/groups/${oldGroup}/students`, owner, 'POST', { studentIds: [movingId, stayingId] });
    assert.equal(many.status, 200, await many.clone().text());
    assert.deepEqual(await many.json(), { added: 1, alreadyInGroup: 1, fullRoomLessons: 0 });
    assert.equal((await (await call(`${ws}/groups/${oldGroup}/students`, owner, 'POST', { studentIds: [movingId] })).json()).alreadyInGroup, 1);
    assert.deepEqual(await roster(oldLesson, 27), [movingId, stayingId].sort(), 'students who join later are in the planned lessons too');
    assert.equal((await call(`${ws}/groups/${oldGroup}/students`, teacher, 'POST', { studentIds: [movingId] })).status, 404, 'the owner adds many');
    const movedStudent = await call(`${ws}/groups/${oldGroup}/students/${movingId}/move`, owner, 'POST', { toGroupId: newGroup });
    assert.equal(movedStudent.status, 200, await movedStudent.clone().text());
    assert.deepEqual(await roster(oldLesson, 27), [stayingId], 'the moved student leaves the old group’s lessons');
    assert.deepEqual(await roster(newLesson, 28), [movingId, memberId].sort(), 'and joins the new group’s');
    const counts = Object.fromEntries((await (await call(`${ws}/groups`, owner)).json()).map(item => [item.id, item.studentCount]));
    assert.equal(counts[oldGroup], 1);
    assert.equal(counts[newGroup], 2);
    const archiveGroupAsk = await call(`${ws}/groups/${oldGroup}/archive`, owner, 'POST');
    assert.equal(archiveGroupAsk.status, 409);
    assert.deepEqual(await archiveGroupAsk.json(), { code: 'Group.HasPlannedLessonsOrStudents', lessons: 1, students: 1 });
    const archivedGroup = await call(`${ws}/groups/${oldGroup}/archive?force=true`, owner, 'POST');
    assert.equal(archivedGroup.status, 200, await archivedGroup.clone().text());
    assert.deepEqual(await archivedGroup.json(), { cancelledLessons: 1, removedStudents: 1 });
    assert.ok((await (await call(`${ws}/groups`, owner)).json()).find(item => item.id === oldGroup).archivedAt, 'the archived group is listed, marked');
    assert.equal((await (await call(`${ws}/groups/${oldGroup}/students/${stayingId}`, owner, 'POST')).json()).code, 'Group.Archived');
    assert.equal((await (await call(`${ws}/lessons`, owner, 'POST', { id: randomUUID(), courseId: endCourse, groupId: oldGroup, studentId: null,
      teacherUserId: teacherId, roomId: null, startsAt: `${turkeyDay(29)}T15:30:00+03:00`, endsAt: `${turkeyDay(29)}T16:00:00+03:00` })).json()).code, 'Group.Archived');
    assert.equal((await call(`${ws}/groups/${oldGroup}/restore`, owner, 'POST')).status, 204);
    assert.equal((await call(`${ws}/groups/${oldGroup}/archive`, owner, 'POST')).status, 200, 'nothing left to ask about');
    const deletedOld = await call(`${ws}/groups/${oldGroup}`, owner, 'DELETE');
    assert.equal(deletedOld.status, 200, await deletedOld.clone().text());
    const deleteNewAsk = await call(`${ws}/groups/${newGroup}`, owner, 'DELETE');
    assert.deepEqual(await deleteNewAsk.json(), { code: 'Group.HasPlannedLessonsOrStudents', lessons: 1, students: 2 });
    assert.equal((await call(`${ws}/groups/${newGroup}?force=true`, teacher, 'DELETE')).status, 404, 'only the owner deletes a group');
    assert.equal((await call(`${ws}/groups/${newGroup}?force=true`, owner, 'DELETE')).status, 200);
    const groupsLeft = (await (await call(`${ws}/groups`, owner)).json()).map(item => item.id);
    assert.equal(groupsLeft.includes(oldGroup) || groupsLeft.includes(newGroup), false, 'both groups are gone');
    assert.equal((await (await call(`${ws}/groups/${groupId}`, owner, 'DELETE')).json()).code, 'Group.InUse', 'a group with history is archived instead');
    const csv = 'ad,e-posta,telefon\nTEST CSV Öğrenci,,\n';
    const csvPreview = await (await call(`${ws}/imports/students/preview`, owner, 'POST', { csv })).json();
    const csvCommit = await call(`${ws}/imports/students`, owner, 'POST', { previewId: csvPreview.previewId, csv, groupId: csvGroup });
    assert.equal(csvCommit.status, 200, await csvCommit.clone().text());
    assert.equal((await csvCommit.json()).joinedGroupCount, 1, 'the CSV students join the chosen group');
    assert.equal((await (await call(`${ws}/groups`, owner)).json()).find(item => item.id === csvGroup).studentCount, 1);

    // Bulk teacher e-mail invitations: valid, invalid, duplicate; non-owner blocked; >100 refused; pending renewed.
    const bulkValidId = randomUUID();
    const bulkMixed = await call(`${ws}/teacher-email-invitations/bulk`, owner, 'POST', {
      items: [
        { id: bulkValidId, email: ' TEST-Toplu@Example.com ', displayName: 'TEST Toplu Öğretmen' },
        { id: randomUUID(), email: 'gecersiz-adres', displayName: 'Hatalı' },
        { id: randomUUID(), email: 'test-toplu@example.com', displayName: 'Tekrar' }
      ]
    });
    assert.equal(bulkMixed.status, 200, await bulkMixed.clone().text());
    const bulkMixedBody = await bulkMixed.json();
    assert.deepEqual((({ sent, renewed, skipped }) => ({ sent, renewed, skipped }))(bulkMixedBody), { sent: 1, renewed: 0, skipped: 2 });
    assert.deepEqual(bulkMixedBody.rows.map(row => ({ rowIndex: row.rowIndex, status: row.status })), [
      { rowIndex: 0, status: 'Sent' },
      { rowIndex: 1, status: 'InvalidEmail' },
      { rowIndex: 2, status: 'Duplicate' }
    ]);
    assert.equal(bulkMixedBody.rows[0].invitation.id, bulkValidId);
    assert.equal(bulkMixedBody.rows[0].invitation.displayName, 'TEST Toplu Öğretmen');

    // Sending an already pending address in bulk renews it instead of creating a duplicate.
    const bulkRenew = await call(`${ws}/teacher-email-invitations/bulk`, owner, 'POST', {
      items: [{ id: randomUUID(), email: 'test-toplu@example.com', displayName: 'TEST Toplu Güncel' }]
    });
    assert.equal(bulkRenew.status, 200, await bulkRenew.clone().text());
    const bulkRenewBody = await bulkRenew.json();
    assert.deepEqual((({ sent, renewed, skipped }) => ({ sent, renewed, skipped }))(bulkRenewBody), { sent: 0, renewed: 1, skipped: 0 });
    assert.equal(bulkRenewBody.rows[0].status, 'Renewed');
    assert.equal(bulkRenewBody.rows[0].invitation.id, bulkValidId);

    // Non-owner (teacher) gets 404; empty or >100 items get 400 Invitation.InvalidBulk.
    assert.equal((await call(`${ws}/teacher-email-invitations/bulk`, teacher, 'POST', {
      items: [{ id: randomUUID(), email: 'yasak@example.com', displayName: null }]
    })).status, 404, 'only the owner sends bulk invitations');
    const bulkEmpty = await call(`${ws}/teacher-email-invitations/bulk`, owner, 'POST', { items: [] });
    assert.equal(bulkEmpty.status, 400);
    assert.equal((await bulkEmpty.json()).code, 'Invitation.InvalidBulk');
    const tooManyItems = Array.from({ length: 101 }, (_, i) => ({ id: randomUUID(), email: `ogretmen${i}@example.com`, displayName: null }));
    const bulkTooMany = await call(`${ws}/teacher-email-invitations/bulk`, owner, 'POST', { items: tooManyItems });
    assert.equal(bulkTooMany.status, 400);
    assert.equal((await bulkTooMany.json()).code, 'Invitation.InvalidBulk');

    // Student import with group, one-to-one teacher and guardian columns (15.12.2026).
    const siblings = 'ad;e-posta;grup;öğretmen;veli adı;veli e-posta;yakınlık\n'
      + 'TEST Kardeş Bir;kardes1@example.com;TEST CSV;;TEST Veli;veli@example.com;Anne\n'
      + 'TEST Kardeş İki;kardes2@example.com;;TEST Öğretmen;TEST Veli;VELI@example.com;\n';
    const siblingsPreview = await (await call(`${ws}/imports/students/preview`, owner, 'POST', { csv: siblings })).json();
    assert.equal(siblingsPreview.readyCount, 2, JSON.stringify(siblingsPreview));
    assert.ok(siblingsPreview.rows[0].groupName.endsWith('/ TEST CSV'), 'the group is shown with its course');
    assert.equal(siblingsPreview.rows[1].teacherName, 'TEST Öğretmen');
    assert.deepEqual(siblingsPreview.rows.map(row => row.relationship), ['Anne', 'Veli']);
    const siblingsCommit = await call(`${ws}/imports/students`, owner, 'POST', { previewId: siblingsPreview.previewId, csv: siblings });
    assert.equal(siblingsCommit.status, 200, await siblingsCommit.clone().text());
    assert.deepEqual((({ createdCount, joinedGroupCount, guardianLinkedCount }) => ({ createdCount, joinedGroupCount, guardianLinkedCount }))(
      await siblingsCommit.json()), { createdCount: 2, joinedGroupCount: 1, guardianLinkedCount: 2 });
    assert.equal((await (await call(`${ws}/guardians`, owner)).json()).filter(item => item.email === 'veli@example.com').length, 1,
      'two siblings share one guardian');
    const siblingRows = (await (await call(`${ws}/students/search?q=Karde%C5%9F&status=all&take=10`, owner)).json()).items;
    assert.equal(siblingRows.find(item => item.displayName === 'TEST Kardeş İki').oneToOneTeacherUserId, teacherId);
    const kardesBir = siblingRows.find(item => item.displayName === 'TEST Kardeş Bir');
    assert.deepEqual(kardesBir.groups.map(item => item.name), ['TEST CSV']);

    // A cell that matches nothing stops the row, and so the import.
    const unknownGroupCsv = 'ad;grup\nTEST Gruba Yok;YOK GRUP\n';
    const unknownGroupPreview = await (await call(`${ws}/imports/students/preview`, owner, 'POST', { csv: unknownGroupCsv })).json();
    assert.equal(unknownGroupPreview.invalidCount, 1);
    assert.equal(unknownGroupPreview.rows[0].error, 'Grup bulunamadı: YOK GRUP');
    const unknownGroupCommit = await call(`${ws}/imports/students`, owner, 'POST', { previewId: unknownGroupPreview.previewId, csv: unknownGroupCsv });
    assert.equal((await unknownGroupCommit.json()).code, 'StudentImport.ResolveRows');

    // A teacher adds students too, and sees the contact of his own students only.
    const ownStudentId = randomUUID();
    const ownStudent = await call(`${ws}/students`, teacher, 'POST', { id: ownStudentId, displayName: 'TEST Öğretmenin Öğrencisi',
      email: 'kendi@example.com', phoneNumber: '0532 000 00 01' });
    assert.equal(ownStudent.status, 201, await ownStudent.clone().text());
    const teacherList = await (await call(`${ws}/students`, teacher)).json();
    const ownRow = teacherList.find(item => item.id === ownStudentId);
    assert.deepEqual((({ email, phoneNumber, createdByMe }) => ({ email, phoneNumber, createdByMe }))(ownRow),
      { email: 'kendi@example.com', phoneNumber: '0532 000 00 01', createdByMe: true }, 'his own student: contact visible');
    const othersRow = teacherList.find(item => item.id === kardesBir.id);
    assert.ok(othersRow, 'the owner\'s student in his group is listed');
    assert.equal(othersRow.email, null, 'but without the contact');
    const teacherSearch = (await (await call(`${ws}/students/search?q=kardes1&take=10`, teacher)).json()).items;
    assert.equal(teacherSearch.length, 0, 'a teacher cannot find a student by a contact he may not see');
    assert.equal((await (await call(`${ws}/students/${kardesBir.id}/guardians`, teacher)).json())[0].email, null);
    assert.equal((await (await call(`${ws}/students/search?q=kendi&take=10`, teacher)).json()).items[0].oneToOneTeacherUserId, teacherId,
      'a student without a group becomes the teacher\'s one-to-one student');

    // A teacher edits his own student but does not archive him, and cannot use another teacher's group.
    assert.equal((await call(`${ws}/students/${ownStudentId}`, teacher, 'PUT', { displayName: 'TEST Öğretmenin Öğrencisi',
      email: 'kendi@example.com', phoneNumber: '0532 000 00 02', isActive: true })).status, 200);
    assert.equal((await call(`${ws}/students/${ownStudentId}`, teacher, 'PUT', { displayName: 'TEST Öğretmenin Öğrencisi',
      email: 'kendi@example.com', phoneNumber: '0532 000 00 02', isActive: false })).status, 404, 'archiving stays the owner\'s');
    assert.equal((await call(`${ws}/students/${kardesBir.id}`, teacher, 'PUT', { displayName: 'TEST Kardeş Bir',
      email: null, phoneNumber: null, isActive: true })).status, 404, 'not a student he added');
    const ownerGroup = randomUUID();
    assert.equal((await call(`${ws}/groups`, owner, 'POST', { id: ownerGroup, courseId, teacherUserId: ownerId, name: 'TEST Sahip Grubu' })).status, 201);
    const foreignCsv = 'ad;grup\nTEST Yabancı Grup;TEST Sahip Grubu\n';
    const foreignPreview = await (await call(`${ws}/imports/students/preview`, teacher, 'POST', { csv: foreignCsv })).json();
    assert.equal(foreignPreview.rows[0].error, 'Bu grup sizin değil: TEST Sahip Grubu');
    const plainCsv = 'ad;e-posta\nTEST Öğretmen Aktarımı;aktarim@example.com\n';
    const plainPreview = await (await call(`${ws}/imports/students/preview`, teacher, 'POST', { csv: plainCsv })).json();
    assert.equal((await (await call(`${ws}/imports/students`, teacher, 'POST', { previewId: plainPreview.previewId, csv: plainCsv,
      groupId: ownerGroup })).json()).code, 'StudentImport.InvalidGroup');
    const plainCommit = await call(`${ws}/imports/students`, teacher, 'POST', { previewId: plainPreview.previewId, csv: plainCsv });
    assert.equal(plainCommit.status, 200, await plainCommit.clone().text());
    assert.equal((await (await call(`${ws}/students`, teacher)).json()).find(item => item.email === 'aktarim@example.com')?.createdByMe, true);
    const ownerGuardian = (await (await call(`${ws}/guardians`, owner)).json()).find(item => item.email === 'veli@example.com');
    assert.equal((await call(`${ws}/students/${ownStudentId}/guardians`, teacher, 'POST', { guardianId: ownerGuardian.id,
      displayName: null, email: null, phoneNumber: null, relationship: 1 })).status, 404, 'no linking another guardian of the workspace');
    assert.equal((await call(`${ws}/students/${ownStudentId}/guardians`, teacher, 'POST', { guardianId: randomUUID(),
      displayName: 'TEST Öğretmenin Velisi', email: 'ogretmen-veli@example.com', phoneNumber: null, relationship: 3 })).status, 201);
    assert.equal((await call(`${ws}/imports/students/preview`, outsider, 'POST', { csv: plainCsv })).status, 404);

    // Reports as PDF files (15.12.2026).
    const pdf = await call(`${ws}/documents/pdf`, teacher, 'POST', { title: 'Öğrenci listesi', scope: 'TEST',
      sections: [{ headers: ['Öğrenci', 'Durum'], rows: [['Şule Çağ', 'Etkin']] }] });
    assert.equal(pdf.status, 200, await pdf.clone().text());
    assert.equal(pdf.headers.get('content-type'), 'application/pdf');
    assert.equal(Buffer.from(await pdf.arrayBuffer()).subarray(0, 5).toString('ascii'), '%PDF-');
    assert.equal((await call(`${ws}/documents/pdf`, outsider, 'POST', { title: 'X', sections: [{ headers: ['A'], rows: [] }] })).status, 404);
    assert.equal((await (await call(`${ws}/documents/pdf`, owner, 'POST', { title: 'X', sections: [] })).json()).code, 'Pdf.InvalidDocument');

    // A teacher taken out of the institution earns nothing from the next day on; the month so far stays (23.12.2026).
    assert.equal((await setRule(1, 400)).status, 200);
    assert.equal((await call(`${ws}/members/${teacherId}/revoke`, owner, 'POST')).status, 204);
    const gone = await payOf();
    assert.deepEqual([gone.isActive, gone.earned, gone.rules.at(-1).kind], [false, 400, 'None']);
    assert.equal((await call(myPay, teacher)).status, 404);
    assert.equal((await setRule(1, 500)).status, 404, 'no new rule for someone who left');
  } finally {
    child.kill();
    stub.close();
  }
});
