import { LegislationArticle, LegislationDocument } from '../../core/models';

/**
 * 21.12.2026: search in a law text. Letters are folded one to one (ı→i, ş→s, â→a, upper→lower), so "vekalet" finds
 * "vekâlet" and a match's position in the folded text is its position in the original text.
 */
const FOLD: Record<string, string> = {
  'ı': 'i', 'İ': 'i', 'I': 'i', 'ş': 's', 'Ş': 's', 'ğ': 'g', 'Ğ': 'g', 'ç': 'c', 'Ç': 'c', 'ö': 'o', 'Ö': 'o', 'ü': 'u', 'Ü': 'u',
  'â': 'a', 'Â': 'a', 'î': 'i', 'Î': 'i', 'û': 'u', 'Û': 'u'
};

export function fold(text: string): string {
  let out = '';
  for (const ch of text) {
    const f = FOLD[ch] ?? ch.toLowerCase();
    out += f.length === ch.length ? f : ch;
  }
  return out;
}

/** "31", "md 31", "madde 31", "ek 1", "ek madde 1", "geçici 2" → the article key; anything else → null. */
export function articleKeyFromQuery(query: string): string | null {
  const q = fold(query.trim()).replace(/\./g, ' ').replace(/\s+/g, ' ');
  const m = q.match(/^(?:(ek|gecici) )?(?:(?:md|madde) )?(\d+(?:\/[a-z])?)$/);
  if (!m) return null;
  const num = m[2].replace('/', '');
  return m[1] === 'ek' ? `ek-${num}` : m[1] === 'gecici' ? `gecici-${num}` : num;
}

export function searchTerms(query: string): string[] {
  return fold(query).split(/\s+/).map(t => t.replace(/^[^\p{L}\p{N}]+|[^\p{L}\p{N}]+$/gu, '')).filter(t => t.length >= 2);
}

export interface Hit { article: LegislationArticle; section: string }

/** Articles holding every term (in the label, heading, text or notes), in law order. */
export function search(doc: LegislationDocument, query: string): Hit[] {
  const terms = searchTerms(query);
  if (!terms.length) return [];
  const hits: Hit[] = [];
  for (const s of doc.sections)
    for (const a of s.articles) {
      const text = fold([a.label, a.heading, ...a.paragraphs, ...(a.notes ?? [])].join('\n'));
      if (terms.every(t => text.includes(t))) hits.push({ article: a, section: s.title });
    }
  return hits;
}

export interface Part { text: string; hit: boolean }

/** Splits a text into plain and matching parts for highlighting. */
export function highlight(text: string, terms: string[]): Part[] {
  if (!terms.length) return [{ text, hit: false }];
  const folded = fold(text);
  const marks = new Array<boolean>(text.length).fill(false);
  for (const t of terms) {
    let i = folded.indexOf(t);
    while (i >= 0) { marks.fill(true, i, i + t.length); i = folded.indexOf(t, i + t.length); }
  }
  const parts: Part[] = [];
  for (let i = 0; i < text.length; i++) {
    const last = parts[parts.length - 1];
    if (last && last.hit === marks[i]) last.text += text[i];
    else parts.push({ text: text[i], hit: marks[i] });
  }
  return parts;
}
