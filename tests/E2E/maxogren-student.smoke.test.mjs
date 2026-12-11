import { test } from 'node:test';
import assert from 'node:assert/strict';
import { createServer } from 'node:http';
import { readFile } from 'node:fs/promises';
import { createRequire } from 'node:module';
import { extname, resolve, sep } from 'node:path';
import { fileURLToPath } from 'node:url';
import { chromium } from '@playwright/test';

// ADR-004 L1.8 (09.12.2026): the production build of maxöğren in a real browser with isolated API fixtures: sign-in,
// lessons, a topic page, a lesson page item with a note, a topic test answered and submitted, the result with the key,
// the reports; axe finds no serious accessibility problem on the main screens, in light and dark.
const root = fileURLToPath(new URL('../../', import.meta.url));
const dist = resolve(root, 'clients/admin-panel/dist/maxogren/browser');
const axeSource = await readFile(createRequire(import.meta.url).resolve('axe-core/axe.min.js'), 'utf8');
const student = '7a1b2c3d-4e5f-4a60-8b9c-0d1e2f3a4b5c';
const types = { '.html': 'text/html', '.js': 'text/javascript', '.css': 'text/css', '.svg': 'image/svg+xml', '.woff2': 'font/woff2', '.json': 'application/json',
  '.webmanifest': 'application/manifest+json', '.txt': 'text/plain' };
const doc = text => ({ type: 'doc', content: [{ type: 'paragraph', content: [{ type: 'text', text }] }] });

function token() {
  const encode = value => Buffer.from(JSON.stringify(value)).toString('base64url');
  return `${encode({ alg: 'HS256' })}.${encode({ sub: student, role: 'Student', platform_product: 'learning', email: 'ogrenci@example.test',
    exp: Math.floor(Date.now() / 1000) + 900 })}.fixture`;
}

const lesson = { id: 'l1', name: 'LGS Matematik', examCode: 'LGS', grade: 8, topicCount: 1 };
const question = { stem: doc('3/4 + 1/4 kaçtır?'), parts: [{ id: 'a', points: 1, interaction: { type: 'single', choices: [
  { id: 'A', content: doc('1') }, { id: 'B', content: doc('1/2') }, { id: 'C', content: doc('2') }] } }] };

async function withApp(action) {
  const server = createServer(async (request, response) => {
    const url = new URL(request.url, 'http://127.0.0.1');
    const path = resolve(dist, '.' + decodeURIComponent(url.pathname));
    if (path !== dist && !path.startsWith(dist + sep)) { response.writeHead(403).end(); return; }
    const file = extname(path) ? path : resolve(dist, 'index.html');
    try { const data = await readFile(file); response.writeHead(200, { 'content-type': types[extname(file)] ?? 'application/octet-stream' }); response.end(data); }
    catch { response.writeHead(404).end(); }
  });
  await new Promise(done => server.listen(0, '127.0.0.1', done));
  const base = `http://127.0.0.1:${server.address().port}`;
  let browser;
  try {
    browser = await chromium.launch({ headless: true, ...(process.env.CONTENT_SMOKE_CHROMIUM_EXECUTABLE_PATH ? { executablePath: process.env.CONTENT_SMOKE_CHROMIUM_EXECUTABLE_PATH } : {}) });
    const page = await browser.newPage({ viewport: { width: 1280, height: 900 }, locale: 'tr-TR', timezoneId: 'Europe/Istanbul' });
    const errors = [];
    page.on('pageerror', error => errors.push(error.message));
    page.setDefaultTimeout(15000);
    // axe reads colours mid-animation otherwise; the reduced-motion path is the one checked.
    await page.emulateMedia({ reducedMotion: 'reduce' });
    const state = { signedIn: false, answered: null, submitted: false, notes: [], study: [] };
    await page.route('**/api/**', async route => {
      const request = route.request(); const url = new URL(request.url()); const path = url.pathname; const method = request.method();
      const json = (body, status = 200) => route.fulfill({ status, json: body });
      if (path === '/api/auth/refresh-token') return state.signedIn ? json({ accessToken: token() }) : json({ code: 'Auth.Refresh' }, 400);
      if (path === '/api/auth/captcha-config') return json({ enabled: false, siteKey: null });
      if (path === '/api/auth/learning/login') { state.signedIn = true; return json({ accessToken: token() }); }
      if (path === '/api/auth/revoke-token') { state.signedIn = false; return route.fulfill({ status: 204 }); }
      assert.match(request.headers()['authorization'] ?? '', /^Bearer [^.]+\.[^.]+\.fixture$/, 'Every learning call carries the bearer token.');
      // ADR-004 L2.4: Bildirimler (notification inbox) and Velim (Identity parent links).
      if (path === '/api/notifications/inbox') return json({ unreadCount: state.read ? 0 : 1, items: [{ id: 'n1', category: 'Assignment', title: 'Yeni ödev: Kesirler ödevi',
        body: '8-A Matematik sınıfında yeni bir ödevin var.', link: '/odev/a1', createdAtUtc: '2026-12-09T09:00:00Z', isRead: !!state.read }] });
      if (path === '/api/notifications/inbox/read') { state.read = true; return route.fulfill({ status: 204 }); }
      if (path === '/api/users/me' && method === 'GET') return json({ email: 'ada@example.test', firstName: 'Ada', lastName: 'Yılmaz', hasPassword: true });
      if (path === '/api/users/me' && method === 'PUT') { state.renamed = request.postDataJSON(); return route.fulfill({ status: 204 }); }
      if (path === '/api/users/me/change-password') { state.password = request.postDataJSON(); return route.fulfill({ status: 200 }); }
      if (path === '/api/users/me/parent-links') return json([{ id: 'pl1', parentUserId: 'p1', parentName: 'Ayşe Yılmaz', studentUserId: 'u1', studentName: 'Ada',
        relationship: 'Mother', status: state.parentApproved ? 'Verified' : 'Pending', requestedAt: '2026-12-08T09:00:00Z', verifiedAt: state.parentApproved ? '2026-12-09T09:00:00Z' : null,
        products: [{ product: 'Learning', studentHasAccess: true, visibleToParent: state.learningVisible !== false }] }]);
      if (path === '/api/users/me/parent-links/pl1/approve') { state.parentApproved = true; return route.fulfill({ status: 204 }); }
      if (path === '/api/users/me/parent-links/pl1/products') { state.learningVisible = request.postDataJSON().learning; return route.fulfill({ status: 204 }); }
      // ADR-004 L3.2: Paketlerim (the shared billing page, product learning).
      if (path === '/api/billing/v1/me') return json({ productCode: 'learning', productName: 'maxöğren', requireSubscription: true, salesOpen: true,
        entitlements: [], subscriptions: [], pendingOrders: [] });
      if (path === '/api/billing/v1/catalog/learning') return json({ productCode: 'learning', productName: 'maxöğren', requireSubscription: true, salesOpen: true,
        bankAccounts: [], plans: [{ id: 'pl-lgs', name: 'maxöğren LGS (1 yıl)', description: 'LGS ve 8. sınıfın bütün dersleri.', buyerType: 'Individual', price: 1490,
          currency: 'TRY', durationDays: 365, trialDays: 0, seatCount: null, extraSeatPrice: null, isContactOnly: false, features: ['Konu anlatımı', 'Konu testleri'], productCodes: ['learning'] }] });
      if (path === '/api/billing/v1/orders') return json([]);
      if (path === '/api/billing/v1/organizations') return json([]);
      const p = path.replace('/api/learning/v1', '');
      // ADR-005 A4: Çalışma yardımcısı. Off unless a test turns it on (then the menu shows it).
      if (p === '/tutor' && method === 'GET' && state.tutor) return json({ enabled: true, consented: !!state.tutorConsent, consentVersion: 'v-test' });
      if (p === '/tutor/consent' && method === 'POST') { state.tutorConsent = request.postDataJSON().version; return json({ enabled: true, consented: true, consentVersion: 'v-test' }); }
      if (p === '/tutor/conversations' && method === 'POST') return state.tutorConsent ? json({ conversationId: 'tc1', topicId: 't1', topicName: 'Kesirlerle toplama' })
        : json({ code: 'Learning.TutorConsent', message: 'Önce onay.' }, 403);
      if (p === '/tutor/conversations/tc1/messages') {
        const text = request.postDataJSON().text; state.tutorTexts = [...(state.tutorTexts ?? []), text];
        const sse = events => route.fulfill({ status: 200, contentType: 'text/event-stream', body: events.map(([name, data]) => `event: ${name}\ndata: ${JSON.stringify(data)}\n\n`).join('') });
        if (text === 'kesil' && !state.tutorBroke) { state.tutorBroke = true; return sse([['delta', { text: 'Yarım yanıt' }], ['error', { code: 'Learning.TutorBroken', message: 'Yanıt yarıda kesildi. Yeniden dene.' }]]); }
        if (text === 'zor durumdayım') return sse([['done', { reply: 'Bunu bir yetişkinle konuşman iyi olur. ALO 183.', blocked: true }]]);
        if (text === 'kapalı') return json({ code: 'Learning.TutorUnavailable', message: 'Şu an kullanılamıyor.' }, 503);
        return sse([['delta', { text: 'Paydalar eşitse ' }], ['delta', { text: 'paylar toplanır.' }], ['done', { reply: 'Paydalar eşitse paylar toplanır.', blocked: false }]]);
      }
      // ADR-004 L4.3: "Öğretmeninden" and "Bildir".
      if (p === '/mastery') return json([
        { outcomeId: 'o1', code: 'M.8.1.1', name: 'Kesirlerle toplama yapar.', topicId: 't1', topicName: 'Kesirlerle toplama', lessonName: 'LGS Matematik', answered: 5, percent: 40, level: 'Gap', lastAnsweredAt: '2026-12-09T09:00:00Z' },
        { outcomeId: 'o2', code: 'M.8.1.2', name: 'Kesirleri karşılaştırır.', topicId: 't1', topicName: 'Kesirlerle toplama', lessonName: 'LGS Matematik', answered: 4, percent: 90, level: 'Mastered', lastAnsweredAt: '2026-12-09T09:00:00Z' }]);
      if (p === '/topics/t1/teacher-items') return json([{ contentId: 'tc1', versionNo: 1, type: 'Lesson', title: 'Öğretmenimin özeti', className: '8-A Matematik' },
        { contentId: 'tq1', versionNo: 1, type: 'Question', title: 'Öğretmenimin sorusu', className: '8-A Matematik' }]);
      if (p === '/topics/t1/teacher-items/tq1') return json({ topicId: 't1', media: [], content: { contentId: 'tq1', versionNo: 1, type: 'Question', title: 'Öğretmenimin sorusu', body: question } });
      if (p === '/topics/t1/teacher-items/tq1/check') { const picked = request.postDataJSON().response.parts; state.checked = picked; const ok = Object.values(picked)[0] === 'A';
        return json({ score: ok ? 1 : 0, max: 1, needsManual: false, correct: ok }); }
      // An open-ended question the teacher has already graded: the answer comes back closed, with the grade and the note.
      if (p === '/topics/t1/teacher-items/te1') return json({ topicId: 't1', media: [], content: { contentId: 'te1', versionNo: 1, type: 'Question', title: 'Açıkla',
        body: { stem: doc('Kesir nedir? Açıkla.'), parts: [{ id: 'a', points: 1, interaction: { type: 'essay' } }] } },
        answer: { response: { parts: { a: 'Kesir bir bütünün parçasıdır.' } }, needsManual: true, correct: false, attempts: 1, answeredAt: '2026-12-09T10:00:00Z',
          gradePercent: 80, gradeNote: 'İyi, bir örnek ekle.', gradedAt: '2026-12-09T11:00:00Z' } });
      if (p === '/topics/t1/teacher-items/tc1') return json({ topicId: 't1', media: [], content: { contentId: 'tc1', versionNo: 1, type: 'Lesson', title: 'Öğretmenimin özeti',
        body: { objectives: doc('Kesirleri hatırla.'), blocks: [{ id: 'b1', type: 'text', content: doc('Paydalar eşitse paylar toplanır.') }] } } });
      if (p === '/reports' && method === 'POST') { state.reported = request.postDataJSON(); return json({ id: 'r1' }); }
      if (p === '/catalog') return json({ hasAccess: true, exams: ['LGS'], grades: [8], lessons: [lesson] });
      if (p === '/reports') return json({ topicsCompleted: state.submitted ? 1 : 0, topicsStarted: 1, studyMinutes: 12, tests: state.submitted ? 1 : 0,
        averagePercent: state.submitted ? 100 : null, correct: state.submitted ? 1 : 0, wrong: 0, empty: 0,
        lessons: [{ lessonId: 'l1', lessonName: 'LGS Matematik', topicsCompleted: state.submitted ? 1 : 0, topicsStarted: 1, tests: state.submitted ? 1 : 0,
          averagePercent: state.submitted ? 100 : null, studyMinutes: 12 }], recentTests: [] });
      if (p === '/lessons/l1') return json({ lesson, units: [{ id: 'u1', name: 'Kesirler', order: 1, topics: [{ id: 't1', name: 'Kesirlerle toplama', order: 1, itemCount: 2, estimatedMinutes: 15 }] }] });
      if (p === '/lessons/l1/progress') return json(state.submitted ? [{ topicId: 't1', status: 'Completed', bestScorePercent: 100 }] : []);
      if (p === '/topics/t1') return json({ topicId: 't1', name: 'Kesirlerle toplama', lessonId: 'l1', lessonName: 'LGS Matematik', unitName: 'Kesirler', sections: [
        { role: 'Lecture', name: 'Konu anlatımı', items: [{ id: 'i1', contentId: 'c1', contentType: 'Lesson', title: 'Kesirleri toplamak', role: 'Lecture', roleName: 'Konu anlatımı', sortOrder: 1, requiredForCompletion: true, estimatedMinutes: 10 }] },
        { role: 'TopicTest', name: 'Konu testi', items: [{ id: 'i2', contentId: 'c2', contentType: 'Question', title: 'Kesir sorusu', role: 'TopicTest', roleName: 'Konu testi', sortOrder: 2, requiredForCompletion: false, estimatedMinutes: null }] }] });
      if (p === '/topics/t1/progress') return json({ topicId: 't1', status: 'InProgress', completedAt: null, bestScorePercent: null, lastScorePercent: null, itemsCompleted: 0, itemsTotal: 2, items: [] });
      if (p === '/tests' && method === 'GET') return json([]);
      if (p === '/favorites' && method === 'GET') return json([]);
      if (p === '/favorites' && method === 'POST') return json({ id: 'f1', kind: 'Topic', targetId: 't1', createdAt: '2026-12-09T09:00:00Z' });
      if (p === '/flagged') return json([]);
      if (p === '/notes' && method === 'GET') return json(state.notes);
      if (p === '/notes' && method === 'POST') { const note = { id: 'n1', itemId: 'i1', topicId: 't1', text: request.postDataJSON().text, atSeconds: null, createdAt: '2026-12-09T09:00:00Z', updatedAt: null }; state.notes.push(note); return json(note); }
      if (p === '/items/i1') return json({ itemId: 'i1', topicId: 't1', media: [], content: { contentId: 'c1', versionNo: 1, type: 'Lesson', title: 'Kesirleri toplamak',
        body: { objectives: doc('Paydaları eşit kesirleri toplarsın.'), blocks: [{ id: 'b1', type: 'text', content: doc('Paydalar eşitse paylar toplanır.') }] } } });
      if (p === '/items/i1/study') { state.study.push(request.postDataJSON()); return json({ itemId: 'i1', positionSeconds: null, secondsSpent: 30, completedAt: request.postDataJSON().completed ? '2026-12-09T09:01:00Z' : null }); }
      if (p === '/items/i2/tests') return json(session());
      if (p === '/tests/s1') return json(session());
      if (p === '/tests/s1/answers/1') { const body = request.postDataJSON(); if (body.response !== undefined) state.answered = body.response; return route.fulfill({ status: 204 }); }
      if (p === '/tests/s1/submit' || p === '/tests/s1/result') { state.submitted = true; return json(result()); }
      if (p === '/classes' && method === 'GET') return json(state.joined ? [{ id: 'k1', name: '8-A Matematik', joinedAt: '2026-12-09T09:00:00Z' }] : []);
      if (p === '/classes/join') {
        if (request.postDataJSON().code !== 'ABCD2345') return json({ detail: 'Bu kodla bir sınıf bulunamadı. Kodu öğretmeninden tekrar iste.' }, 400);
        state.joined = true; return json({ id: 'k1', name: '8-A Matematik', joinedAt: '2026-12-09T09:00:00Z' });
      }
      const row = () => ({ id: 'a1', title: 'Kesirler ödevi', className: '8-A Matematik', availableFrom: null, dueAt: new Date(Date.now() + 3 * 86400000).toISOString(),
        allowLate: false, status: state.assignmentSubmitted ? 'Graded' : 'Assigned', submittedAt: null, late: false, percent: state.assignmentSubmitted ? 100 : null,
        needsGrading: false, items: 1, itemsDone: state.assignmentSubmitted ? 1 : 0, isOpen: !state.assignmentSubmitted });
      if (p === '/assignments') return json(state.joined ? [row()] : []);
      if (p === '/assignments/a1') return json({ assignment: row(), instructions: 'Videoyu izle.', teacherNote: null, items: [{ id: 'ai1', packageItemId: 'i1', topicId: 't1',
        contentType: 'Lesson', title: 'Kesirleri toplamak', role: 'Lecture', roleName: 'Konu anlatımı', isTest: false, done: state.assignmentSubmitted, sessionId: null, percent: null }] });
      if (p === '/assignments/a1/submit') { state.assignmentSubmitted = true; return json(row()); }
      if (p === '/me/export') return route.fulfill({ status: 200, contentType: 'application/json', body: JSON.stringify({ service: 'maxöğren', notes: [] }) });
      return json({ detail: 'beklenmeyen çağrı ' + method + ' ' + p }, 404);
    });
    function session() {
      return { id: 's1', topicId: 't1', packageItemId: 'i2', kind: 'TopicTest', status: state.submitted ? 'Submitted' : 'InProgress', startedAt: new Date().toISOString(),
        deadlineAt: null, questions: [{ index: 1, contentId: 'c2', versionNo: 1, points: null, body: question, media: [], response: state.answered, flagged: false }] };
    }
    function result() {
      return { id: 's1', topicId: 't1', kind: 'TopicTest', startedAt: '2026-12-09T09:00:00Z', submittedAt: '2026-12-09T09:05:00Z', score: 1, max: 1, percent: 100,
        correct: 1, wrong: 0, empty: 0, net: 1, needsManual: false, questions: [{ index: 1, contentId: 'c2', versionNo: 1, outcome: 'Correct', score: 1, max: 1,
          response: state.answered, solution: { ...question, parts: [{ ...question.parts[0], interaction: { ...question.parts[0].interaction, correct: 'A' } }], solution: doc('3/4 + 1/4 = 4/4 = 1') }, flagged: false }] };
    }
    await action(page, base, state);
    assert.deepEqual(errors, []);
  } finally { await browser?.close(); await new Promise(done => server.close(done)); }
}

async function axe(page, label) {
  await page.addScriptTag({ content: axeSource });
  const result = await page.evaluate(async () => (await globalThis.axe.run(document, { resultTypes: ['violations'] })).violations
    .filter(v => v.impact === 'serious' || v.impact === 'critical').map(v => `${v.id}: ${v.nodes.map(n => n.target.join(' ')).slice(0, 3).join(', ')}`));
  assert.deepEqual(result, [], `${label}: ${result.join('\n')}`);
  if (process.env.MAXOGREN_SCREENSHOTS) await page.screenshot({ path: `${process.env.MAXOGREN_SCREENSHOTS}/${label.replace(/[^a-zçğıöşü]+/gi, '-')}.png`, fullPage: true });
}

test('a student signs in, studies a topic, takes its test and sees the result and the report', { timeout: 120000 }, async () => {
  await withApp(async (page, base, state) => {
    await page.goto(`${base}/ders/l1`);
    await page.waitForURL(/\/giris\?donus=%2Fders%2Fl1/);
    await page.locator('h1', { hasText: "maxöğren'e giriş yap" }).waitFor();
    await axe(page, 'giriş');
    await page.locator('input[name=email]').fill('ogrenci@example.test');
    await page.locator('input[name=password]').fill('gizli-sifre');
    await page.locator('button[type=submit]').click();
    await page.waitForURL(/\/ders\/l1$/);
    await page.locator('h1', { hasText: 'LGS Matematik' }).waitFor();

    await page.locator('a', { hasText: 'Derslerim' }).first().click();
    await page.locator('a.card', { hasText: 'LGS Matematik' }).waitFor();
    await axe(page, 'ana sayfa');
    await page.locator('a.card', { hasText: 'LGS Matematik' }).click();
    await page.locator('a', { hasText: 'Kesirlerle toplama' }).click();
    await page.locator('h1', { hasText: 'Kesirlerle toplama' }).waitFor();
    await axe(page, 'konu');
    await page.locator('button', { hasText: 'Takibe al' }).click();
    await page.locator('button', { hasText: 'Takipten çıkar' }).waitFor();

    await page.locator('a', { hasText: 'Kesirleri toplamak' }).click();
    await page.getByText('Paydalar eşitse paylar toplanır.').waitFor();
    await page.locator('textarea[name=note]').fill('Paydaya dikkat');
    await page.locator('button', { hasText: 'Not ekle' }).click();
    await page.locator('.note-list', { hasText: 'Paydaya dikkat' }).waitFor();
    await axe(page, 'içerik');
    await page.locator('button', { hasText: 'Bitirdim' }).click();
    await page.locator('button', { hasText: 'Bitirdin' }).waitFor();
    assert.ok(state.study.some(report => report.completed === true));

    await page.locator('a', { hasText: 'Konuya dön' }).click();
    await page.locator('button', { hasText: 'Kesir sorusu' }).click();
    await page.waitForURL(/\/test\/s1$/);
    await page.locator('label.choice', { hasText: '1/2' }).waitFor();
    await axe(page, 'test');
    await page.locator('label.choice').first().click();
    await page.waitForFunction(() => true);
    await page.locator('button', { hasText: 'Testi bitir' }).click();
    await page.locator('button', { hasText: 'Teslim et' }).click();
    await page.waitForURL(/\/test\/s1\/sonuc$/);
    await page.locator('h1', { hasText: 'Test sonucun' }).waitFor();
    assert.deepEqual(state.answered, { parts: { a: 'A' } });
    await page.locator('summary', { hasText: 'Doğru cevap ve çözüm' }).click();
    await page.getByText('3/4 + 1/4 = 4/4 = 1').waitFor();
    await axe(page, 'sonuç');

    await page.locator('nav a', { hasText: 'Raporlarım' }).click();
    await page.locator('th a', { hasText: 'LGS Matematik' }).waitFor();
    await page.locator('[data-testid=gaps]').getByText('Kesirlerle toplama yapar.').waitFor();
    await axe(page, 'raporlar');
    await page.evaluate(() => document.documentElement.classList.add('dark'));
    await axe(page, 'raporlar (koyu)');
  });
});

test('a student joins a class with its code, hands in an assignment and downloads their data', { timeout: 120000 }, async () => {
  await withApp(async (page, base, state) => {
    state.signedIn = true;
    await page.goto(`${base}/odevlerim`);
    await page.locator('h1', { hasText: 'Ödevlerim' }).waitFor();
    await page.getByText('Bekleyen ödevin yok.').waitFor();
    await page.locator('input[name=code]').fill('YANLIS99');
    await page.locator('button', { hasText: 'Sınıfa katıl' }).click();
    await page.getByText('Bu kodla bir sınıf bulunamadı').waitFor();
    await page.locator('input[name=code]').fill('ABCD2345');
    await page.locator('button', { hasText: 'Sınıfa katıl' }).click();
    await page.locator('a.card', { hasText: 'Kesirler ödevi' }).waitFor();
    await axe(page, 'ödevlerim');
    await page.locator('a.card', { hasText: 'Kesirler ödevi' }).click();
    await page.getByText('Videoyu izle.').waitFor();
    await axe(page, 'ödev');
    await page.locator('button', { hasText: 'Ödevi teslim et' }).click();
    await page.locator('button', { hasText: /^Teslim et$/ }).click();
    await page.getByText('Başarın %100.').waitFor();

    await page.locator('nav a', { hasText: 'Raporlarım' }).click();
    const download = page.waitForEvent('download');
    await page.locator('button', { hasText: 'Verilerimi indir' }).click();
    assert.equal((await download).suggestedFilename(), 'maxogren-verilerim.json');
  });
});

test('a student reads a notification and decides what their parent sees (L2.4)', { timeout: 120000 }, async () => {
  await withApp(async (page, base, state) => {
    state.signedIn = true; state.joined = true;
    await page.goto(`${base}/`);
    // 11.12.2026: the left menu carries the unread count (the bell is the phone's top bar).
    const inbox = page.locator('.side a[href="/bildirimler"]');
    await inbox.locator('.nav-badge', { hasText: '1' }).waitFor();
    await inbox.click();
    await page.locator('h1', { hasText: 'Bildirimler' }).waitFor();
    await page.getByText('Yeni ödev: Kesirler ödevi').waitFor();
    await axe(page, 'bildirimler');
    await page.locator('button.item', { hasText: 'Yeni ödev' }).click();
    await page.getByText('Videoyu izle.').waitFor();
    await inbox.locator('.nav-badge').waitFor({ state: 'detached' });

    await page.locator('nav a', { hasText: 'Velim' }).click();
    await page.locator('button', { hasText: 'Onayla' }).click();
    await page.getByText('Ayşe Yılmaz artık velin olarak bağlı.').waitFor();
    const toggle = page.locator('[data-testid="learning-visibility"]');
    await toggle.waitFor();
    await axe(page, 'velim');
    await toggle.click();
    await page.getByText('Velin maxöğren ilerlemeni artık görmüyor.').waitFor();
    assert.equal(state.learningVisible, false);

    await page.locator('.side a[href="/profilim"]').click();
    await page.locator('h1', { hasText: 'Profilim' }).waitFor();
    await page.locator('input[name=firstName]').fill('Ayşe');
    await page.locator('button', { hasText: 'Kaydet' }).click();
    await page.getByText('Adın kaydedildi').waitFor();
    assert.deepEqual(state.renamed, { firstName: 'Ayşe', lastName: 'Yılmaz' });
    await axe(page, 'profilim');

    await page.locator('nav a', { hasText: 'Paketlerim' }).click();
    await page.getByText('maxöğren LGS (1 yıl)').waitFor();
    await axe(page, 'paketlerim');
  });
});

test('a student opens a teacher item on the topic and reports a mistake (L4.3)', { timeout: 120000 }, async () => {
  await withApp(async (page, base, state) => {
    state.signedIn = true;
    await page.goto(`${base}/konu/t1`);
    await page.locator('h2', { hasText: 'Öğretmeninden' }).waitFor();
    await page.locator('a.item', { hasText: 'Öğretmenimin özeti' }).click();
    await page.getByText('Öğretmeninin hazırladığı içerik.').waitFor();
    await page.locator('button', { hasText: 'Bildir' }).click();
    await page.locator('select[name=reason]').selectOption('Hatalı bilgi');
    await page.locator('textarea[name=reportNote]').fill('Örnek yanlış.');
    await axe(page, 'bildir');
    await page.locator('button', { hasText: 'Gönder' }).click();
    await page.getByText('Bildirimin editörlere ulaştı').waitFor();
    assert.deepEqual(state.reported, { contentId: 'tc1', versionNo: 1, reason: 'Hatalı bilgi', note: 'Örnek yanlış.' });

    // A teacher's question is solved on its page and checked on the server.
    await page.goto(`${base}/konu/t1`);
    await page.locator('a.item', { hasText: 'Öğretmenimin sorusu' }).click();
    await page.locator('mo-question input[type=radio]').nth(1).check();
    await page.locator('button', { hasText: 'Cevabımı kontrol et' }).click();
    await page.locator('[data-testid=answer-check]', { hasText: 'Olmadı' }).waitFor();
    await page.locator('mo-question input[type=radio]').first().check();
    await page.locator('button', { hasText: 'Cevabımı kontrol et' }).click();
    await page.locator('[data-testid=answer-check]', { hasText: 'Doğru!' }).waitFor();
    await axe(page, 'öğretmen sorusu');

    await page.goto(`${base}/icerik/te1?ogretmen=t1`);
    await page.locator('[data-testid=answer-grade]', { hasText: '%80' }).waitFor();
    assert.match(await page.locator('[data-testid=answer-grade]').innerText(), /İyi, bir örnek ekle\./);
    assert.equal(await page.locator('mo-question textarea').inputValue(), 'Kesir bir bütünün parçasıdır.');
    assert.equal(await page.locator('mo-question textarea').isDisabled(), true);
    assert.equal(await page.locator('button', { hasText: 'Cevabımı' }).count(), 0);
    await axe(page, 'değerlendirilmiş açık uçlu cevap');
  });
});

test('the study helper asks for consent, streams the reply and handles a stopped, a broken and an unavailable answer (ADR-005 A4)', { timeout: 120000 }, async () => {
  await withApp(async (page, base, state) => {
    state.signedIn = true; state.tutor = true;
    await page.goto(`${base}/konu/t1`);
    await page.locator('a.button', { hasText: 'Çalışma yardımcısına sor' }).click();
    // Nothing starts before the consent.
    await page.locator('[data-testid=tutor-consent]').waitFor();
    await axe(page, 'yardımcı onay');
    assert.equal(await page.locator('button', { hasText: 'Onayla ve başla' }).isDisabled(), true);
    await page.locator('input[name=agree]').check();
    await page.locator('button', { hasText: 'Onayla ve başla' }).click();
    await page.getByText('Konu: Kesirlerle toplama').waitFor();
    assert.equal(state.tutorConsent, 'v-test');

    const ask = async text => { await page.locator('textarea[name=text]').fill(text); await page.locator('button', { hasText: 'Gönder' }).click(); };
    await ask('Paydalar neden eşit olmalı?');
    await page.locator('.lines li', { hasText: 'Paydalar eşitse paylar toplanır.' }).waitFor();
    await axe(page, 'yardımcı');

    // Moderation stopped the message: the safe text is shown as it is.
    await ask('zor durumdayım');
    await page.locator('.lines li.blocked', { hasText: 'Bunu bir yetişkinle konuşman iyi olur. ALO 183.' }).waitFor();

    // A reply that breaks off is removed; "Yeniden dene" sends the same message again.
    await ask('kesil');
    await page.locator('button', { hasText: 'Yeniden dene' }).waitFor();
    assert.equal(await page.getByText('Yarım yanıt').count(), 0);
    await page.locator('button', { hasText: 'Yeniden dene' }).click();
    await page.locator('.lines li', { hasText: 'Paydalar eşitse paylar toplanır.' }).nth(1).waitFor();
    assert.equal(state.tutorTexts.filter(text => text === 'kesil').length, 2);
    assert.equal(await page.locator('.lines li.me', { hasText: 'kesil' }).count(), 1);

    await ask('kapalı');
    await page.locator('[data-testid=tutor-unavailable]').waitFor();
  });
});

test('without ai-service the study helper is not in the menu (ADR-005 A4)', { timeout: 60000 }, async () => {
  await withApp(async (page, base, state) => {
    state.signedIn = true;
    await page.goto(`${base}/konu/t1`);
    await page.locator('h1', { hasText: 'Kesirlerle toplama' }).waitFor();
    assert.equal(await page.locator('nav a', { hasText: 'Çalışma yardımcısı' }).count(), 0);
    assert.equal(await page.getByText('Çalışma yardımcısına sor').count(), 0);
  });
});
