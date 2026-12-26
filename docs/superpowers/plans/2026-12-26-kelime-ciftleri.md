# Kelime Çiftleri Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Add the "Kelime Çiftleri" exercise: the student taps the cards whose two real words differ, over three short rounds.

**Architecture:** Same shape as Hedef Avı: a rules class in Domain, a session partial in Infrastructure that owns layout, clock and score, and one client engine drawn by the universal player. New here: rounds with a review screen that stops the clock, and taps shown at once while a client outbox sends them one by one.

**Tech Stack:** .NET 10 / EF Core, Angular 22 (Karma/Jasmine), Node test runner, PostgreSQL content pack, Playwright.

**Spec:** `docs/superpowers/specs/2026-12-26-kelime-ciftleri-design.md`

## Global Constraints

- UI and error texts Turkish; code comments short and English; keep each file's line endings.
- Engine `word_pairs`, type name `WordPairs`, display name `Kelime Çiftleri`, category `attention-and-eye-movement`.
- 3 rounds × 12 cards, 4 different per round. Score = found / 12 × 100 − 5 × wrong, min 0, **no penalty cap**.
- Touch target ≥ 44px; state never by colour alone; no `text-transform` on the words.
- Under `content-packs/` only the new `word-pairs/` folder. No program changes. No push or production step without the user's approval.
- PR 489 changes the same pause line and the same baseline file. Merge `origin/main` into this branch once 489 is in, before Task 6.

Paths: `S` = `services/speed-reading-service`, `P` = `clients/speed-reading/src/app/features/student/exercises/universal-player`, `U` = `tests/Unit/SpeedReading.Application.UnitTests`.

## Review Focus

1. Fast taps on a slow connection: every tap counts once and in order (Task 4, `sends_taps_one_by_one`).
2. A pause while the review screen is open: that time is not subtracted twice (Task 3, `Pause_during_review_is_not_counted_twice`).
3. Time runs out in round 1: unopened rounds count as missed, but their pairs are never shown (Task 3, `Timeout_scores_partial_result`).
4. An admin saves a pool that is too small or repeats a word: a Turkish error on save, not a broken session (Task 2).
5. A long word on a 360px phone: the card does not overflow and the two words stay side by side (Task 7).

---

### Task 1: Word pool

**Files:**
- Create: `content-packs/word-pairs/v1/pairs.json`, `content-packs/word-pairs/v1/pairs.test.mjs`

**Interfaces:**
- Produces: `pairs.json` = `{ "young": { "1": [["kasa","masa"], …], … "5": […] }, "adult": { … } }`; `young` = Çocuk + Genç, `adult` = Genç yetişkin + Yetişkin.

- [ ] **Step 1: Write the failing test.** For both bands and levels 1–5 assert:
  - exactly 24 pairs and 48 distinct words;
  - every word matches `/^[abcçdefgğhıijklmnoöprsştuüvyz]{3,12}$/`;
  - level 1: equal length, only index 0 differs;
  - level 2: equal length, one index > 0 differs, and that letter pair is not in the level 3 set;
  - level 3: equal length, one index differs, and the letter pair is one of ı/i, o/ö, u/ü, c/ç, s/ş, g/ğ;
  - level 4: one swap of two neighbouring letters turns one word into the other;
  - level 5: both words ≥ 7 letters, and one substitution or one neighbour swap apart;
  - per level, the average word length of `adult` ≥ that of `young`.
- [ ] **Step 2:** `node --test content-packs/word-pairs/v1/pairs.test.mjs` → FAIL (file missing).
- [ ] **Step 3: Write the 240 pairs.** Real, current Turkish words, inflected forms allowed, nothing rude or unfit for age 9. Level 4 draws on vowel-drop nouns (resim–resmi, şehir–şehri, fikir–fikri, burun–burnu).
- [ ] **Step 4:** Run again → PASS.
- [ ] **Step 5:** Commit `feat(speed-reading): word pool for Kelime Çiftleri`.
- [ ] **Step 6: User review.** Show the list as a table per band and level. Tasks 2–5 may go on meanwhile; **Task 6 waits for the user's approval**.

### Task 2: Rules and catalogue registration

**Files:**
- Create: `S/SpeedReading.Domain/Sessions/WordPairsRules.cs`, `U/WordPairsTests.cs`
- Modify: `S/SpeedReading.Domain/Catalog/ExerciseConfigurationRules.cs` (engine list, alias `wordpairs`, validation call), `S/SpeedReading.Domain/Catalog/ExerciseTaxonomy.cs`, `S/SpeedReading.Domain/Gamification/AchievementCriteriaRules.cs`, `S/SpeedReading.Application/ExerciseSessions/SpeedReadingMeasurementCapabilities.cs`, `S/SpeedReading.Application/DailyProgress/SpeedReadingDailyProgressContracts.cs` (duration from `timeLimit`) — each beside its `target_hunt` / `TargetHunt` entry

**Interfaces:**
- Produces, in `SpeedReading.Domain.Sessions`:

```csharp
public sealed record WordPair(string First, string Second);
public sealed record WordPairCard(string First, string Second); // different when First != Second
public sealed record WordPairsSettings(IReadOnlyList<WordPair> Pairs, int Rounds, int CardsPerRound, int DifferentPerRound, int TimeLimitSeconds);
public static class WordPairsRules
{
    public const string EngineType = "word_pairs";
    public static WordPairsSettings Read(JsonElement engineConfig);                       // ArgumentException, Turkish message
    public static WordPairCard[] CreateLayout(WordPairsSettings settings, Random random); // rounds one after another
    public static decimal Accuracy(int hits, int falseTaps, int targets);
    public static decimal Score(int hits, int falseTaps, int targets);
}
```

- Config: `{ pairs: [["kasa","masa"], …], rounds, cardsPerRound, differentPerRound, timeLimit }`. Ranges: rounds 1–5, cardsPerRound 6–16, differentPerRound 1 to half the cards, timeLimit 20–600, words 2–14 letters without spaces.

- [ ] **Step 1: Write the failing tests**
  - `Score_has_no_penalty_cap`: `Score(12,0,12)==100`, `Score(12,6,12)==70`, `Score(12,7,12)==65`, `Score(12,20,12)==0`, `Score(6,0,12)==50`; `Accuracy(12,4,12)==75`.
  - `Layout_never_repeats_a_word_and_hides_no_clue`, over 50 seeds with 24 pairs: 36 cards; exactly 4 different in each block of 12; no word on two cards; every same card's word comes from a pair not used as a different card.
  - `Read_rejects`: a repeated word; a pair of equal words; a word with a space; `rounds: 0`; `differentPerRound: 7` of 12; and a pool smaller than `different + ceil(same / 2)` (23 pairs for 3 × 12 / 4). Every message is Turkish.
  - `Catalogue_knows_word_pairs`: `NormalizeEngineType("WordPairs") == "word_pairs"`, category `attention-and-eye-movement`, `AchievementCriteriaRules` accepts `WordPairs`, estimated duration of `timeLimit: 120` is 120 seconds.
- [ ] **Step 2:** `dotnet test tests/Unit/SpeedReading.Application.UnitTests --filter "FullyQualifiedName~WordPairs"` → FAIL (types missing).
- [ ] **Step 3: Implement.** Layout: shuffle the pairs; the first `rounds × different` become different cards with random word order; the words of the rest, shuffled, become the same cards; then shuffle inside each round.
- [ ] **Step 4:** Same command → PASS.
- [ ] **Step 5:** Commit `feat(speed-reading): word pairs rules and catalogue entry`.

### Task 3: Server session

**Files:**
- Create: `S/SpeedReading.Infrastructure/Persistence/OwnedSpeedReadingExerciseSessions.WordPairs.cs`
- Modify: `S/SpeedReading.Infrastructure/Persistence/OwnedSpeedReadingExerciseSessions.cs` — all 11 lines that call `IsTargetHunt(state)` (lines 552–3999) get the matching `IsWordPairs(state)` branch
- Test: `U/WordPairsSessionTests.cs`

**Interfaces:**
- Consumes: `WordPairsRules` (Task 2).
- Produces, camelCase in `initialData` and `detailedResults`: `wordPairsCards: {first, second}[]`, `wordPairsCardsPerRound`, `wordPairsRound` (0-based), `wordPairsInReview`, `wordPairsHits: int[]`, `wordPairsFalseTaps: int[]`, `totalSteps` = 12, `timeLimitSeconds`.
- Actions: `word_pairs_start`, `word_pairs_tap` (`index` over all 36 cards), `word_pairs_end_round`, `word_pairs_next_round`, `word_pairs_finish` (time is up).
- `feedbackData`: `{ hits, falseTaps, round, inReview, timeElapsed, accuracy, score }`.

- [ ] **Step 1: Write the failing tests**
  - `Perfect_play_scores_100`: all 12 found over three rounds; score 100, `CorrectCount` 12, no WPM.
  - `Wrong_taps_cost_five_each`: 12 found and 7 wrong → 65.
  - `Tap_outside_the_open_round_or_repeated_is_invalid`.
  - `Finding_the_fourth_pair_opens_review`: `inReview` true; a tap in review is invalid; `next_round` opens round 1; round 3 completes without a review.
  - `End_round_keeps_missed_pairs_missed`: 2 of 4 found, `end_round`, then 8 found → score 83.33.
  - `Review_time_is_not_counted`: 10 s play, 60 s review, 10 s play → 20 s.
  - `Pause_during_review_is_not_counted_twice`: as above, with a 30 s pause inside the review → still 20 s.
  - `Pause_in_a_round_is_not_counted`.
  - `Timeout_scores_partial_result`: 3 found, `finish` at the limit → completed, score 25, time spent = limit.
  - `Tap_up_to_two_seconds_late_counts`: at limit + 1.5 s it is a hit; at limit + 2.5 s the session completes without it.
  - `Same_action_id_counts_once`.
  - `Incomplete_session_cannot_be_completed`: Turkish error.
- [ ] **Step 2:** `dotnet test tests/Unit/SpeedReading.Application.UnitTests --filter "FullyQualifiedName~WordPairsSession"` → FAIL.
- [ ] **Step 3: Implement.** Active time comes from `ErrorAnalysisActiveMs`. Entering review stores `WordPairsReviewStartedAt = now` and `WordPairsPausedMsAtReview = ReadingPausedMilliseconds`, and freezes elapsed time. `next_round` **sets** `ReadingPausedMilliseconds = WordPairsPausedMsAtReview + (now − WordPairsReviewStartedAt)`; setting, not adding, makes a pause inside the review harmless.
- [ ] **Step 4:** Same command → PASS; then the whole unit project. Only `GroupingCatalogPackTests.Twenty_age_level_settings…` may fail on Windows; it failed before this work.
- [ ] **Step 5:** Commit `feat(speed-reading): server session for word pairs`.

### Task 4: Client engine

**Files:**
- Create: `P/engines/word-pairs.engine.ts`, `P/engines/word-pairs.engine.spec.ts`
- Modify: `P/engines/engine-factory.ts`

**Interfaces:**
- Consumes: Task 3 field, action and feedback names; the `BaseEngine` interface.
- Produces: `class WordPairsEngine implements BaseEngine` with

```ts
getRoundCards(): { index: number; first: string; second: string }[];
getRound(): number;            // 1-based, for display
getRoundCount(): number;
getFoundInRound(): number;
getDifferentPerRound(): number;
getColumns(): number;          // 4; CSS makes it 2 on phones
isHit(index: number): boolean;
isFalseTap(index: number): boolean;
isInReview(): boolean;
getReviewPairs(): ReviewPair[]; // different pairs of the round, with found flag
getMissedPairs(): ReviewPair[]; // opened rounds only, for the result
endRound(): void; nextRound(): void; forceComplete(): void;
isAwaitingServer(): boolean; hasFailedAction(): boolean; retryServerAction(): void;
reconcileServerResponse(action: any, response: any): void;
getRemainingSeconds(): number;
```

  `ReviewPair = { first: LetterPart[]; second: LetterPart[]; found: boolean }`, `LetterPart = { text: string; differs: boolean }`; plus exported `markDifference(a: string, b: string): [LetterPart[], LetterPart[]]`.

- [ ] **Step 1: Write the failing tests**
  - `marks_a_tap_at_once`: with no server response yet, `isHit` / `isFalseTap` is already true.
  - `sends_taps_one_by_one`: three quick taps → one `onAction`; each response releases the next; order kept.
  - `keeps_failed_tap_for_retry`: an invalid response → `hasFailedAction()`; `retryServerAction()` resends the same `actionId`; later taps wait behind it.
  - `fourth_pair_opens_review_and_stops_the_clock`; `ignores_taps_and_pause_in_review`.
  - `ignores_pause_while_sending` (as Hedef Avı does).
  - `timeout_finishes_after_the_outbox_is_empty`.
  - `server_result_wins`: score and accuracy come from the last feedback.
  - `preview_plays_without_a_server`: local layout from `engineConfig`, score `12 found, 7 wrong → 65`.
  - `markDifference('resim','resmi')` marks `im` / `mi`; `markDifference('yarın','yarım')` marks `n` / `m`.
- [ ] **Step 2:** In `clients/speed-reading`: `npx ng test --watch=false --browsers=ChromeHeadless --include="**/word-pairs.engine.spec.ts"` → FAIL.
- [ ] **Step 3: Implement.** Outbox: an array of actions; only its head is in flight; a valid response removes it. While the outbox is not empty, local marks are kept and feedback only updates score and elapsed time.
- [ ] **Step 4:** Same command → PASS.
- [ ] **Step 5:** Commit `feat(speed-reading): word pairs engine`.

### Task 5: Player screens and labels

**Files:**
- Modify: `P/exercise-player.component.ts` / `.html` / `.scss`, `clients/speed-reading/src/app/features/student/daily-exercises/daily-exercises.component.ts`, `clients/speed-reading/src/app/features/student/exercises/exercises-list.component.ts`, `clients/speed-reading/src/app/shared/utils/exercise-type-label.ts` and its spec, `clients/shared/utils/speed-reading-report-labels.ts`, `clients/admin-panel/src/app/features/dashboard/pages/speed-reading-catalog.ts` — each beside its Hedef Avı entry
- Test: `P/word-pairs-player.spec.ts`

**Interfaces:**
- Consumes: `WordPairsEngine` (Task 4), result fields (Task 3).

- [ ] **Step 1: Write the failing tests**
  - `word_pairs` pauses on the server (`usesServerPause`), auto-pauses in a round, and does neither in review.
  - `onAction` goes through `enqueueAction` to `reconcileServerResponse`.
  - A card is a `<button>` labelled `kasa, masa`, and after a tap `kasa, masa: doğru` or `kasa, masa: yanlış`.
  - The review lists 4 pairs, with `Kaçırdın` on missed ones.
  - The result shows found, missed and wrong counts and the missed pairs, and no reading speed.
  - `exerciseTypeLabel('WordPairs') === 'Kelime Çiftleri'`.
- [ ] **Step 2:** Run with `--include="**/word-pairs-player.spec.ts"` → FAIL.
- [ ] **Step 3: Implement.** Load the `eduivme-design` skill first. Fixed copy:
  - Ready: `Her kartta iki kelime var. Kelimeler farklıysa karta dokun, aynıysa geç.`
  - Running: `Farklı olan çiftlere dokun`, `Tur 1/3`, `Bulunan 2/4`, `Turu bitir`.
  - Review: `Bu turdaki farklı çiftler`, `Buldun`, `Kaçırdın`, `Sonraki tur`.
  - Failure: `Dokunuşun kaydedilemedi.` with `Tekrar dene`.
  - Icon `compare_arrows`, group `Odaklanma`, tone `mint`. Grid: 4 columns, 2 below 600px; cards at least 56px high.
- [ ] **Step 4:** `npx ng test --watch=false --browsers=ChromeHeadless` → all pass; `npx ng build` in `clients/speed-reading` and `clients/admin-panel` → success.
- [ ] **Step 5:** Commit `feat(speed-reading): Kelime Çiftleri screens`.

### Task 6: Catalogue pack

**Needs:** the user's approval of the word list (Task 1, Step 6).

**Files:**
- Create in `content-packs/word-pairs/v1/`: `README.md`, `generate.mjs`, `settings.json`, `apply.template.sql`, `apply.sql`, `pack.test.mjs`; and `tests/E2E/word-pairs-catalog.postgres.test.mjs`
- Modify: `.github/workflows/ci.yml` (run both pack tests beside the other `pack.test.mjs` lines)

**Interfaces:**
- Consumes: `pairs.json` (Task 1), config shape (Task 2).
- Produces: type `WordPairs` and 20 exercises titled `Kelime Çiftleri (Seviye N)`, ids from the seed `word-pairs-v1:<ageGroupId>:<level>`.

- [ ] **Step 1: Write the failing tests.** Pack: 20 unique ids, levels 1–5 per age group, 24 pairs each, 3 / 12 / 4, the time limits of the spec table exactly, `apply.sql` equals the rendered template. PostgreSQL: applying twice leaves 20 exercises and one type; a conflicting type or an edited exercise raises an error and changes nothing.
- [ ] **Step 2:** `node --test content-packs/word-pairs/v1/pack.test.mjs` → FAIL.
- [ ] **Step 3: Implement** from `content-packs/target-hunt/v1`, with its age group ids, guards and transaction. README states: not applied to production, no program change, no reading-speed claim.
- [ ] **Step 4:** Pack test → PASS. With a local PostgreSQL: `WORD_PAIRS_TEST_DATABASE_URL=… node --test tests/E2E/word-pairs-catalog.postgres.test.mjs` → PASS; if none is available, report it as not run.
- [ ] **Step 5:** Commit `feat(speed-reading): Kelime Çiftleri catalogue pack`.

### Task 7: Browser check, protected baseline, final checks

**Files:**
- Create: `tests/E2E/specs/speed-reading-word-pairs-ui.spec.mjs`, `tests/E2E/speed-reading-word-pairs.config.mjs` (port 4321)
- Modify: `tests/E2E/support/course-management-protected-baseline.json`

- [ ] **Step 1: Write the UI spec** with a mocked API like the Hedef Avı spec, on desktop and Pixel 5: ready screen → three rounds with one wrong tap and one missed pair → review → result. Also: a 400 ms delay on `/validate` with three quick taps sends three actions; at 360px width a 12-letter pair does not overflow and both words share one line; no page errors.
- [ ] **Step 2:** `npx playwright test -c tests/E2E/speed-reading-word-pairs.config.mjs` → PASS. Look at the screenshots of every screen on both sizes.
- [ ] **Step 3: Refresh the baseline** only for files this branch changed or added: sha256 of LF-normalised content, new paths included. Check that `git diff origin/main --name-only` explains every changed entry.
- [ ] **Step 4:** `node --test tests/E2E/course-management-foundation.contract.test.mjs` → all pass.
- [ ] **Step 5:** Run the full server unit project, the full client tests, both pack tests and both builds once more.
- [ ] **Step 6:** Commit `test(speed-reading): Kelime Çiftleri browser check and baseline`.
- [ ] **Step 7:** Ask the user before pushing or opening a PR. Production needs its own approval: deploy API and client together first, then `apply.sql`.
