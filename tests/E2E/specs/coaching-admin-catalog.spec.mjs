import { test, expect } from '@playwright/test';
import { randomUUID } from 'node:crypto';
import { planningToken } from '../support/coaching-planning-session.mjs';

const api = 'http://127.0.0.1:5006/api';
const adminToken = () => planningToken(randomUUID(), ['SystemAdmin']);
async function session(page, token) {
  await page.route('**/api/auth/refresh-token', route => route.fulfill({ json: { accessToken: token, tokenType: 'Bearer', expiresInMinutes: 15 } }));
}

// ADR-003 B4a (08.12.2026): Koçluk's catalog import (preview, approve, publish) and its screen are removed; the curriculum is
// managed in the curriculum service. The student-plan access checks that shared this test remain.
test('student plans of others are closed to students, teachers and institution admins', async ({ request }) => {
  const headers = { Authorization: `Bearer ${adminToken()}` };
  expect((await request.get(`${api}/coaching-admin/students/${randomUUID()}/study/plans`, { headers: { Authorization: `Bearer ${planningToken()}` } })).status()).toBe(403);
  for (const role of ['Teacher','InstitutionAdmin']) {
    expect((await request.get(`${api}/coaching-admin/students/${randomUUID()}/study/plans`, { headers:{Authorization:`Bearer ${planningToken(randomUUID(),[role])}`} })).status()).toBe(403);
  }
  expect((await request.get(`${api}/coaching-admin/students/${randomUUID()}/study/plans?pageSize=101`,{headers})).status()).toBe(400);
});

test('admin inspects real student revisions and report without student write controls', async ({ page }) => {
  await page.setViewportSize({width:390,height:844});
  const student = randomUUID(); const institution = randomUUID(); const token = adminToken();
  const headers = { Authorization: `Bearer ${planningToken(student)}` };
  const created = await page.request.post(`${api}/coaching/study-planning/plans`, { headers, data: { title: 'Browser inspection plan', tasks: [{ plannedDate: '2026-10-02', title: 'Inspection task', plannedMinutes: 30, topicId: null, isPinned: false }] } });
  expect(created.ok(), await created.text()).toBeTruthy();
  await session(page, token);
  // Existing Identity roster/profile contracts are isolated. New study endpoints use the real Coaching database.
  await page.route('**/api/institutions?*', route => route.fulfill({ json: { items: [{ id: institution, name: 'Fixture institution' }], totalCount: 1 } }));
  await page.route(`**/api/coaching-admin/institutions/${institution}/students?*`, route => route.fulfill({ json: { students: [{ userId: student, firstName: 'Fixture', lastName: 'Student', email: 'fixture@example.invalid', gradeLevel: 10 }], totalCount: 1 } }));
  await page.route(`**/api/coaching-admin/students/${student}/detail`, route => route.fulfill({ json: { studentId: student, totalAssignments: 0, totalExams: 0, totalSessions: 0, totalGoals: 0, assignments: [], exams: [] } }));
  await page.route(`**/api/coaching-admin/students/${student}/history?*`, route => route.fulfill({ json: { items: [], totalCount: 0 } }));
  await page.goto(`/dashboard/coaching/students/${student}?institutionId=${institution}`);
  const panel = page.locator('app-coaching-admin-study');
  await expect(panel.getByRole('button', { name: /Browser inspection plan revizyon/ })).toBeVisible();
  await panel.getByRole('button', { name: /Browser inspection plan revizyon/ }).click();
  await expect(panel.getByText(/Inspection task/)).toBeVisible();
  const report = panel.locator('app-student-study-report');
  await report.getByLabel('Başlangıç', { exact: true }).fill('2026-10-02');
  await report.getByLabel('Bitiş', { exact: true }).fill('2026-10-02');
  await report.getByRole('button', { name: 'Raporu göster' }).click();
  await expect(report.getByText('Bu döneme planlanmış çalışma yok. Başarı oranı hesaplanmadı.', { exact: true })).toBeVisible();
  await expect(report.getByRole('heading', { name: 'Öğrencinin güncel hedefleri' })).toBeVisible();
  await expect(panel.locator('button[type=submit]')).toHaveCount(0);
  await panel.getByRole('button', { name: 'Düzeltme ve işlem geçmişini aç' }).click();
  const corrections=panel.locator('app-coaching-study-corrections');
  await corrections.getByLabel('İşlem gerekçesi').fill('Browser reviewed plan correction');
  await corrections.getByLabel('Düzeltilmiş plan başlığı').fill('Reviewed browser plan');
  await corrections.getByRole('button',{name:'Plan başlığını düzelt'}).click();
  await page.getByRole('dialog').getByRole('button',{name:'Onayla',exact:true}).click();
  await expect(corrections.getByLabel('Düzeltilmiş plan başlığı')).toHaveValue('Reviewed browser plan');
  await corrections.getByRole('button',{name:'İşlem geçmişini yükle'}).click();
  await expect(corrections.getByText(/Browser reviewed plan correction/)).toBeVisible();
  await corrections.getByLabel('İşlem gerekçesi').fill('Browser archive reviewed plan');
  await corrections.getByRole('button',{name:'Planı arşivle'}).click();
  await page.getByRole('dialog').getByRole('button',{name:'Onayla',exact:true}).click();
  await expect(corrections.getByLabel('Düzeltilmiş plan başlığı')).toHaveCount(0);
  await page.route(`**/api/coaching-admin/students/${student}/study/plans?*`,route=>route.fulfill({status:503,json:{message:'Test outage'}}));
  await panel.getByRole('button',{name:'Filtrele / yeniden dene'}).click();
  await expect(panel.getByRole('alert')).toContainText('Plan revizyonları yüklenemedi');
  await page.screenshot({ path: '../../artifacts/local-admin-catalog-e2e/student-review.png', fullPage: true });
});
