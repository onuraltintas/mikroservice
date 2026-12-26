import { test, expect } from '@playwright/test';

// Decision 26.12.2026: "Kelime Çiftleri" — the student taps the cards whose two real words differ, in three rounds.
// The mocked server answers slowly, so fast taps must be marked at once and still be sent one by one.
const exerciseId = '75000000-0000-4000-8000-000000000001';
const typeId = '75000000-0000-4000-8000-000000000002';
const different = [['yarın', 'yarım'], ['resim', 'resmi'], ['acı', 'açı'], ['sorumluluğu', 'sorumluluğa'],
  ['sorunsuzu', 'sorunsuza'], ['kol', 'yol'], ['göz', 'söz'], ['para', 'kara'], ['gemi', 'geri'], ['deve', 'dere'], ['okul', 'okur'], ['kapı', 'kazı']];
const same = ['kitap', 'kalem', 'çalışkan', 'deniz', 'bahçe', 'silgi', 'pencere', 'ağaç'];
// In every round cards 1, 4, 6 and 9 differ.
const places = [1, 4, 6, 9];
const cards = Array.from({ length: 36 }, (_, index) => {
  const round = Math.floor(index / 12), place = places.indexOf(index % 12);
  if (place >= 0) { const [first, second] = different[round * 4 + place]; return { first, second }; }
  const word = same[(index % 12 - places.filter(at => at < index % 12).length) % same.length];
  return { first: word, second: word };
});
const configuration = { engineType: 'word_pairs', engineConfig: { pairs: different, rounds: 3, cardsPerRound: 12, differentPerRound: 4, timeLimit: 120 } };

async function open(page) {
  const actions = [], errors = [];
  const state = { hits: [], falseTaps: [], round: 0, inReview: false, timeElapsed: 0, accuracy: 0, score: 0 };
  let inFlight = 0, mostInFlight = 0;
  page.on('pageerror', error => errors.push(error.message));
  await page.addInitScript(() => localStorage.setItem('currentUser', JSON.stringify({ id: 'test-user' })));
  await page.route('**/api/**', async route => {
    const request = route.request(), path = new URL(request.url()).pathname; let response = { items: [], totalCount: 0 };
    if (path.endsWith('/auth/refresh-token')) response = { id: 'test-user', token: `e30.${Buffer.from(JSON.stringify({ sub: 'test-user', exp: Math.floor(Date.now() / 1000) + 3600, role: 'Student' })).toString('base64url')}.fixture`, roles: ['Student'] };
    else if (path.endsWith(`/exercises/${exerciseId}`)) response = { id: exerciseId, exerciseTypeId: typeId, exerciseTypeName: 'WordPairs', title: 'Kelime Çiftleri (Seviye 2)', difficultyLevel: 2, configurationJson: JSON.stringify(configuration) };
    else if (path.endsWith('/exercise-types')) response = { items: [{ id: typeId, name: 'WordPairs', displayName: 'Kelime Çiftleri', engineType: 'word_pairs', isActive: true }] };
    else if (path.includes('/profile/status')) response = { hasAgeGroupConfiguration: true };
    else if (path.endsWith('/my-modules')) response = { hasSpeedReading: true };
    else if (path.endsWith('/exercise-sessions/start')) response = { sessionId: 'owned-pairs', exerciseId, totalSteps: 12, status: 'Active', configuration,
      initialData: { totalSteps: 12, wordPairsCards: cards, wordPairsCardsPerRound: 12, timeLimitSeconds: 120 } };
    else if (path.endsWith('/validate')) {
      const action = request.postDataJSON(); actions.push(action);
      mostInFlight = Math.max(mostInFlight, ++inFlight);
      await new Promise(resolve => setTimeout(resolve, 400));
      inFlight--;
      let isCorrect = null;
      if (action.action === 'word_pairs_tap') {
        isCorrect = cards[action.index].first !== cards[action.index].second;
        (isCorrect ? state.hits : state.falseTaps).push(action.index);
      }
      const roundOver = state.hits.filter(hit => Math.floor(hit / 12) === state.round).length === 4 || action.action === 'word_pairs_end_round';
      if (action.action === 'word_pairs_next_round') { state.round++; state.inReview = false; }
      else if (roundOver) state.inReview = state.round < 2;
      const done = roundOver && state.round === 2 && action.action !== 'word_pairs_next_round';
      state.timeElapsed += 1000;
      state.score = Math.max(0, Math.round((100 * state.hits.length / 12 - 5 * state.falseTaps.length) * 100) / 100);
      state.accuracy = Math.round(10000 * state.hits.length / (12 + state.falseTaps.length)) / 100;
      response = { isValid: true, isCorrect, isCompleted: done, feedbackData: { ...state } };
    }
    else if (path.endsWith('/exercise-sessions/owned-pairs/complete')) response = { score: state.score, accuracy: state.accuracy,
      rawWPM: null, wordsRead: null, comprehensionScore: null, weightedKDP: null, measurementStatus: 'Measured',
      correctCount: state.hits.length, incorrectCount: state.falseTaps.length,
      detailedResults: { totalSteps: 12, wordPairsHits: state.hits, wordPairsFalseTaps: state.falseTaps, wordPairsRound: 2 } };
    await route.fulfill({ json: response });
  });
  await page.goto(`/student/exercises/universal-player/${exerciseId}`);
  return { actions, errors, mostInFlight: () => mostInFlight };
}

const card = (page, index) => page.locator('.word-pair-card').nth(index);
const overflowing = page => page.locator('.word-pair-card').evaluateAll(items => items
  .filter(item => { const words = [...item.querySelectorAll('span:not(.material-icons)')].map(word => word.getBoundingClientRect());
    const box = item.getBoundingClientRect();
    return words[0].left < box.left || words[1].right > box.right || Math.abs(words[0].top - words[1].top) > 1; })
  .map(item => item.getAttribute('aria-label')));

test('three rounds: instant marks, review between rounds, clear result', async ({ page }, info) => {
  const play = await open(page);
  await expect(page.getByText('Her kartta iki kelime var.')).toBeVisible();
  await page.waitForTimeout(900);
  await page.screenshot({ path: info.outputPath('1-ready.png'), fullPage: true });
  await page.locator('.start-button-large').click();

  await expect(page.locator('.word-pair-card')).toHaveCount(12);
  expect(await overflowing(page)).toEqual([]);
  // Three taps faster than the server answers: marked at once, sent one by one.
  await card(page, 1).click(); await card(page, 4).click(); await card(page, 0).click();
  await expect(card(page, 0)).toHaveAttribute('aria-label', 'kitap, kitap: yanlış', { timeout: 300 });
  await expect(page.getByText('Bulunan 2/4')).toBeVisible();
  await page.screenshot({ path: info.outputPath('2-round.png'), fullPage: true });
  await expect.poll(() => play.actions.length).toBe(4);
  expect(play.actions.slice(1).map(action => action.index)).toEqual([1, 4, 0]);
  expect(play.mostInFlight()).toBe(1);

  await card(page, 6).click();
  await page.getByRole('button', { name: 'Turu bitir' }).click();
  await expect(page.getByRole('heading', { name: 'Bu turdaki farklı çiftler' })).toBeFocused();
  await expect(page.getByText('Kaçırdın')).toHaveCount(1);
  await page.screenshot({ path: info.outputPath('3-review.png'), fullPage: true });

  for (const round of [2, 3]) {
    await page.getByRole('button', { name: 'Sonraki tur' }).click();
    await expect(page.getByText(`Tur ${round}/3`)).toBeVisible();
    expect(await overflowing(page)).toEqual([]);
    for (const place of places) await card(page, place).click();
  }
  await expect(page.getByText('Kaçırdığın çiftler')).toBeVisible();
  await expect(page.getByText('11 / 12')).toBeVisible();
  await page.waitForTimeout(1500);
  await page.screenshot({ path: info.outputPath('4-result.png'), fullPage: true });
  expect(play.errors).toEqual([]);
});

test('long words stay side by side inside the card on a 360px phone', async ({ page }, info) => {
  await page.setViewportSize({ width: 360, height: 760 });
  await open(page);
  await page.locator('.start-button-large').click();
  await expect(page.locator('.word-pair-card')).toHaveCount(12);
  expect(await overflowing(page)).toEqual([]);
  await page.screenshot({ path: info.outputPath('360-long.png'), fullPage: true });
  await page.getByRole('button', { name: 'Turu bitir' }).click();
  await page.getByRole('button', { name: 'Sonraki tur' }).click();
  expect(await overflowing(page)).toEqual([]);
  expect(await page.evaluate(() => document.documentElement.scrollWidth - innerWidth)).toBeLessThanOrEqual(0);
  await page.screenshot({ path: info.outputPath('360.png'), fullPage: true });
});

test('nine-letter words fit their cards on a phone held sideways', async ({ page }) => {
  await page.setViewportSize({ width: 640, height: 760 });
  await open(page);
  await page.locator('.start-button-large').click();
  await page.getByRole('button', { name: 'Turu bitir' }).click();
  await page.getByRole('button', { name: 'Sonraki tur' }).click();
  await expect(card(page, 1)).toHaveAttribute('aria-label', 'sorunsuzu, sorunsuza');
  await expect(card(page, 0)).toBeFocused();
  expect(await overflowing(page)).toEqual([]);
});

test('dark theme keeps the cards readable', async ({ page }, info) => {
  await page.addInitScript(() => localStorage.setItem('sp-theme', 'dark'));
  await open(page);
  await page.locator('.start-button-large').click();
  await expect(page.locator('html')).toHaveAttribute('data-sp-theme', 'dark');
  await expect(page.locator('.word-pairs-container')).not.toHaveCSS('background-color', 'rgb(255, 255, 255)');
  await card(page, 1).click(); await card(page, 0).click();
  await page.screenshot({ path: info.outputPath('dark.png'), fullPage: true });
});
