# Programs v7 (Kelime Çiftleri in daily programs) Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** One warm-up a week changes from Hedef Avı to Kelime Çiftleri in all 20 programs and in the open days of active assignments.

**Architecture:** New content pack `content-packs/programs/v7`, derived from `v6/programs.json` by swapping four slots. The release scripts follow v6 (snapshot → guarded apply/rollback → rehearsal → deploy), but open schedules get a single-slot swap instead of a rebuilt day. No application code changes.

**Tech Stack:** Node 22+ (`node:test`), PostgreSQL 16, POSIX sh.

**Spec:** `docs/superpowers/specs/2026-12-26-programlarda-kelime-ciftleri-design.md`

## Global Constraints

- Program days with `WordPairs`: exactly 6, 13, 18, 25 (`week1.day6`, `week2.day6`, `week3.day4`, `week4.day4`), slot 1.
- Totals stay 20 programs / 560 days / 3570 tasks. Warm-ups per program: 12 eye, 6 `TargetHunt`, 6 `SchulteTable`, 4 `WordPairs`.
- `Description`, `placementLevel`, ids and all other slots are unchanged. `v6` files are not edited.
- `updated_by` and advisory lock name: `system:program-word-pairs-v7`, `speed-reading-program-word-pairs-v7`.
- Snapshots contain student data: keep them in the private release directory, never commit them.
- Live use needs the user's separate approval, after the user has played the exercise live.

## Review Focus

- A student finishes a day between snapshot and apply → apply refuses with "take a fresh snapshot", nothing changes.
- A student already started day 6 (session exists, no log yet) → day 6 keeps Hedef Avı.
- An open day was adapted to another level → `WordPairs` gets that day's level, not the program's.
- An open target day starts with something other than `TargetHunt` or `WordPairs` → preparation stops and names the day; nothing is overwritten.
- Rollback after students trained on the new days → refuses instead of overwriting progress.

---

### Task 1: Rules, programs.json and pack test

**Files:**
- Create: `content-packs/programs/v7/{rules.mjs,generate.mjs,programs.json,pack.test.mjs}`
- Modify: `.github/workflows/ci.yml` (add the pack test after the `word-pairs/v1/pack.test.mjs` line)

**Interfaces:**
- Produces: `WORD_PAIRS_DAYS: number[]` = `[6, 13, 18, 25]`; `revisePattern(pattern) → pattern`;
  `reviseAssignedSchedule(progress, program, exercises) → slots[] | null` (same input shapes as v6).
- `rules.mjs` imports nothing, because the release directory holds a flat copy.
- `programs.json` items: v6 fields without `previousDescription`; `previousPattern` = v6 `pattern`.

- [ ] **Step 1: Write the failing tests** in `pack.test.mjs`:
  - `swaps only the four warm-ups`: for every program and day, slots equal v6, except slot 1 of days 6/13/18/25, where v6 has
    `{type:'TargetHunt',count:1,difficulty:L}` and v7 has `{type:'WordPairs',count:1,difficulty:L}`.
  - `warm-up totals`: per program 12 eye / 6 `TargetHunt` / 6 `SchulteTable` / 4 `WordPairs`; 168 tasks for Child, 182 otherwise; 3570 in all.
  - `every WordPairs slot exists in the catalogue`: a `(ageGroupId, level)` match in `content-packs/word-pairs/v1/settings.json` for each slot.
  - `open schedules change one exercise`: Child/3 v6 schedule, `protectedDays: [1,2,3,4,5,6]`, day 13 `TargetHunt` at level 4 →
    day 6 unchanged, day 13 `WordPairs` level 4, days 18 and 25 `WordPairs` level 3, every other slot deep-equal, same length and order.
  - `revising twice changes nothing`; `schedule: null` → `null`.
  - `unexpected warm-up stops`: day 18 starting with `SchulteTable` → throws `/day 18/`.
  - `missing exercise stops`: catalogue without `WordPairs` → throws `/Missing exercise/`.
- [ ] **Step 2: Run** `node --test content-packs/programs/v7/pack.test.mjs`. Expected: FAIL, `rules.mjs` not found.
- [ ] **Step 3: Implement** the two functions and `generate.mjs` (reads `../v6/programs.json`), then run `node content-packs/programs/v7/generate.mjs`.
  The replacement keeps `WeekNumber`, `DayNumber` and `Order`; the exercise is the active `WordPairs` one with the same `ageId` and the replaced exercise's `level`.
- [ ] **Step 4: Run** the pack test again. Expected: PASS. Run `generate.mjs` once more; `git diff --stat` shows no change to `programs.json`.
- [ ] **Step 5: Commit** `feat(programs): programs v7 with a weekly Kelime Çiftleri warm-up`.

### Task 2: Release scripts and database rehearsal

**Files:**
- Create: `content-packs/programs/v7/{snapshot.sql,prepare-release.mjs,verify.sql,verify-release.mjs,inventory.sql,rehearse.sh,deploy.sh,README.md}`
- Create: `tests/E2E/program-word-pairs-v7.postgres.test.mjs`

**Interfaces:**
- Consumes: Task 1's `reviseAssignedSchedule` and `programs.json`.
- Produces: `prepare-release.mjs <snapshot.json> <release-dir>` writing the same file set as v6.

Start from the v6 files. Differences:
- `prepare-release.mjs`: patches `WeeklyPatternJson` only. `Description` stays in the source-drift check but leaves the
  updates, and leaves the ignored columns of `inventory-protected.sql`, so a changed description fails the comparison.
  Assert that each revised schedule has the same slot count.
- `verify.sql`: `WordPairs` belongs to block 0; add checks that `WordPairs` is on exactly days 6, 13, 18, 25 of every program and
  that totals are 80 `WordPairs`, 120 `TargetHunt`, 120 `SchulteTable`.
- `inventory.sql`: add `wordPairsSlots`.
- `verify-release.mjs`, `rehearse.sh`, `deploy.sh`, `snapshot.sql`: same behaviour as v6.

- [ ] **Step 1: Write the failing database tests**, using v6's test as the pattern and `PROGRAMS_V7_TEST_DATABASE_URL`:
  - `applies, verifies, is idempotent and rolls back exactly` (inventory md5 before = after rollback; first = second apply).
  - `keeps a started day 6`: assignment on day 6 with a session and no log → day 6 `TargetHunt`, days 13/18/25 `WordPairs`.
  - `stops when training activity changed after the snapshot` → `/fresh snapshot/`, inventory unchanged.
  - `rollback refuses after new activity` → `/fresh snapshot/`, inventory unchanged.
  - `stops when a live pattern differs from v6` → `prepare-release.mjs` exits non-zero with `/Live pattern changed/`.
- [ ] **Step 2: Run** against a disposable `postgres:16-alpine` container. Expected: FAIL, release files missing.
- [ ] **Step 3: Add the scripts and README** (decision, days, checks, release order, rollback limits; Turkish, like `word-pairs/v1/README.md`).
- [ ] **Step 4: Run** the database tests (5/5 pass), the pack test, and `sh -n` on both shell scripts. Remove the container.
- [ ] **Step 5: Commit** `feat(programs): guarded release scripts for programs v7`.

### Task 3: Runtime audit against the real schedule builder

**Files:** none (evidence goes into the PR description).

- [ ] **Step 1:** On the server, take a private snapshot, run `prepare-release.mjs`, then `rehearse.sh` with a new disposable database name.
  This only reads the live database. Expected: `PASS: protected data unchanged, idempotence, runtime schedule audit, exact rollback`,
  and `"Programs":20,"Days":560,"Slots":3570` in `rehearsal-audit.log`.
- [ ] **Step 2:** Compare the rehearsal's assignments before and after: only slot 1 of open days 6/13/18/25 differs. Record counts only, no student data.
- [ ] **Step 3:** One independent review of the whole branch, fix important findings, open the PR when the user asks.

## Release (separate approval)

1. Precondition: the user has played Kelime Çiftleri live and approves.
2. Take a fresh snapshot, repeat `prepare-release.mjs` and `rehearse.sh`, then run `deploy.sh`. It stops only the speed-reading API,
   backs up, applies, verifies, audits, restarts and checks health; a failed check rolls back by itself.
3. Check live: 80 `WordPairs` slots, open assignments changed as rehearsed, no service errors.
4. Later rollback: the guarded `rollback.sql` works only until the next training activity. After that, restore the v6 templates
   for new assignments and handle open schedules with a new forward revision.
