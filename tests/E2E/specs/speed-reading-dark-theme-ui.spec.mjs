import { test, expect } from '@playwright/test';
import { readFileSync } from 'node:fs';

// 26.12.2026: running exercises kept a white card in the dark theme while their text turned light (1.2:1).
const typeId = '76000000-0000-4000-8000-000000000001', id = '76000000-0000-4000-8000-000000000002';
const tachistoscope = JSON.parse(readFileSync(new URL('../../../content-packs/tachistoscope-settings/v2/settings.json', import.meta.url), 'utf8'))
  .find(item => item.age === 'Child' && item.level === 5).configuration;
const exercises = [
  { name: 'TargetHunt', engineType: 'target_hunt', configuration: { engineType: 'target_hunt',
    engineConfig: { target: 'b', distractors: ['d', 'p'], rows: 3, columns: 10, targetCount: 3, timeLimit: 60 } } },
  { name: 'Tachistoscope', engineType: 'text_stream', configuration: tachistoscope }
];

/** Steady texts below 4.5:1 (3:1 when large), measured against the painted background. */
function unreadable() {
  const rgba = value => { const m = value.match(/[\d.]+/g).map(Number), k = value.startsWith('color(') ? 255 : 1;
    return [m[0] * k, m[1] * k, m[2] * k, m[3] ?? 1]; };
  const over = (top, back) => [0, 1, 2].map(i => top[i] * top[3] + back[i] * (1 - top[3])).concat(1);
  const light = color => { const [r, g, b] = color.map(x => { x /= 255; return x <= 0.03928 ? x / 12.92 : ((x + 0.055) / 1.055) ** 2.4; });
    return 0.2126 * r + 0.7152 * g + 0.0722 * b; };
  return [...document.querySelectorAll('.game-container *')].filter(element =>
    [...element.childNodes].some(node => node.nodeType === 3 && node.textContent.trim()) && element.getBoundingClientRect().width).flatMap(element => {
    const layers = [];
    for (let node = element; node; node = node.parentElement) {
      layers.unshift(rgba(getComputedStyle(node).backgroundColor));
      if (layers[0][3] === 1) break;
    }
    const back = layers.reduce((below, layer) => over(layer, below), [255, 255, 255, 1]);
    const style = getComputedStyle(element), [low, high] = [light(over(rgba(style.color), back)), light(back)].sort((a, b) => a - b);
    const ratio = (high + 0.05) / (low + 0.05), large = parseFloat(style.fontSize) >= 24;
    return ratio < (large ? 3 : 4.5) ? [`${element.className}: ${ratio.toFixed(2)}`] : [];
  });
}

for (const theme of ['dark', 'light']) for (const exercise of exercises) {
  test(`${exercise.name} is readable while it runs in the ${theme} theme`, async ({ page }, info) => {
    await page.addInitScript(value => { localStorage.setItem('currentUser', JSON.stringify({ id: 'test-user' })); localStorage.setItem('sp-theme', value); }, theme);
    await page.route('**/api/**', async route => {
      const path = new URL(route.request().url()).pathname; let response = { items: [], totalCount: 0 };
      // An admin preview runs in the browser alone and saves nothing.
      if (path.endsWith('/auth/refresh-token')) response = { id: 'test-user', roles: ['Admin'], token: `e30.${Buffer.from(JSON.stringify({ sub: 'test-user', exp: Math.floor(Date.now() / 1000) + 3600, role: 'Admin' })).toString('base64url')}.fixture` };
      else if (path.endsWith('/exercise-types')) response = { items: [{ id: typeId, name: exercise.name, displayName: exercise.name, engineType: exercise.engineType, isActive: true }], totalCount: 1 };
      else if (path.endsWith(`/exercises/${id}`)) response = { id, exerciseTypeId: typeId, exerciseTypeName: exercise.name, title: 'Koyu tema denemesi', difficultyLevel: 5, configurationJson: JSON.stringify(exercise.configuration) };
      else if (path.includes('/profile/status')) response = { hasAgeGroupConfiguration: true };
      else if (path.endsWith('/my-modules')) response = { hasSpeedReading: true };
      await route.fulfill({ json: response });
    });
    await page.goto(`/student/exercises/universal-player/${id}`);
    await page.locator('.start-button-large').click();
    const card = page.locator('.game-container');
    await expect(card).toBeVisible();
    if (theme === 'dark') await expect(page.locator('html')).toHaveAttribute('data-sp-theme', 'dark');
    if (theme === 'dark') await expect(card).not.toHaveCSS('background-color', 'rgb(255, 255, 255)');
    await expect.poll(() => page.evaluate(unreadable)).toEqual([]);
    await page.screenshot({ path: info.outputPath('running.png'), fullPage: true });
  });
}
