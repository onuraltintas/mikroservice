/**
 * User decision 07.12.2026: a catalogue preview remembers which reading texts the previewer has already seen, like a
 * student's sessions do on the server. The memory is kept per user in the browser, survives page reloads and is
 * shared by every exercise, because the reading exercises draw from one shared text pool.
 *
 * Storage can be missing or refuse writes (private mode, quota); the in-memory copy keeps the current tab working.
 */
const STORAGE_PREFIX = 'ho-preview-text-uses:';
/** Enough for every text in the catalogue; the least recently counted entries go first when the list grows past it. */
export const PREVIEW_TEXT_USES_LIMIT = 3000;

const memory = new Map<string, Map<string, number>>();

function storageKey(userId: string | null | undefined): string {
  return STORAGE_PREFIX + (userId || 'preview');
}

function readStored(key: string): Map<string, number> {
  const uses = new Map<string, number>();
  try {
    const raw = localStorage.getItem(key);
    const parsed = raw ? JSON.parse(raw) : null;
    if (Array.isArray(parsed)) {
      for (const entry of parsed) {
        if (Array.isArray(entry) && typeof entry[0] === 'string' && Number.isFinite(entry[1]) && entry[1] > 0)
          uses.set(entry[0], Math.floor(entry[1]));
      }
    }
  } catch {
    // Unreadable or unavailable storage: start empty.
  }
  return uses;
}

/** The previewer's text counts. Always a fresh read, so other tabs' previews are taken into account. */
export function readPreviewTextUses(userId: string | null | undefined): Map<string, number> {
  const key = storageKey(userId);
  const stored = readStored(key);
  const inMemory = memory.get(key);
  if (inMemory) {
    for (const [id, count] of inMemory) stored.set(id, Math.max(stored.get(id) || 0, count));
  }
  memory.set(key, stored);
  return stored;
}

/** Counts one more preview of the text and saves the list. */
export function recordPreviewTextUse(userId: string | null | undefined, textId: string): void {
  if (!textId) return;
  const key = storageKey(userId);
  const uses = readPreviewTextUses(userId);
  const count = (uses.get(textId) || 0) + 1;
  // Re-insert so the map keeps the most recently counted texts at the end.
  uses.delete(textId);
  uses.set(textId, count);
  while (uses.size > PREVIEW_TEXT_USES_LIMIT) uses.delete(uses.keys().next().value as string);
  memory.set(key, uses);
  try {
    localStorage.setItem(key, JSON.stringify([...uses]));
  } catch {
    // Storage full or blocked: the in-memory copy still serves this tab.
  }
}

/** Test helper: forget the in-memory copies. */
export function resetPreviewTextUsesMemory(): void {
  memory.clear();
}
