const tr = 'tr-TR';
const moneyFmt = new Intl.NumberFormat(tr, { minimumFractionDigits: 2, maximumFractionDigits: 2 });
const months = ['Ocak', 'Şubat', 'Mart', 'Nisan', 'Mayıs', 'Haziran', 'Temmuz', 'Ağustos', 'Eylül', 'Ekim', 'Kasım', 'Aralık'];

/** 125050 → "1.250,50 ₺" */
export function money(minor: number | null | undefined, symbol = true): string {
  const v = moneyFmt.format((minor ?? 0) / 100);
  return symbol ? `${v} ₺` : v;
}

/** "1.250,50" / "1250.5" / "1250" → 125050; invalid → null */
export function parseMoney(text: string | number | null | undefined): number | null {
  if (text === null || text === undefined || text === '') return null;
  if (typeof text === 'number') return Number.isFinite(text) ? Math.round(text * 100) : null;
  let s = text.replace(/[₺\s]/g, '');
  if (s.includes(',')) s = s.replace(/\./g, '').replace(',', '.');
  const n = Number(s);
  return Number.isFinite(n) && n >= 0 ? Math.round(n * 100) : null;
}

export function date(value: string | null | undefined): string {
  if (!value) return '—';
  const d = value.length === 10 ? new Date(value + 'T00:00:00') : new Date(value);
  return d.toLocaleDateString(tr, { day: '2-digit', month: '2-digit', year: 'numeric' });
}

export function dateTime(value: string | null | undefined): string {
  if (!value) return '—';
  return new Date(value).toLocaleString(tr, { day: '2-digit', month: '2-digit', year: 'numeric', hour: '2-digit', minute: '2-digit' });
}

export function relative(value: string): string {
  const diff = (Date.now() - new Date(value).getTime()) / 1000;
  if (diff < 60) return 'az önce';
  if (diff < 3600) return `${Math.floor(diff / 60)} dk önce`;
  if (diff < 86400) return `${Math.floor(diff / 3600)} sa önce`;
  if (diff < 86400 * 7) return `${Math.floor(diff / 86400)} gün önce`;
  return date(value);
}

/** "2026-11" → "Kasım 2026" */
export function period(p: string | null | undefined): string {
  if (!p || p.length < 7) return p ?? '';
  return `${months[Number(p.slice(5, 7)) - 1]} ${p.slice(0, 4)}`;
}

export function todayIso(): string {
  const d = new Date();
  return `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, '0')}-${String(d.getDate()).padStart(2, '0')}`;
}

export function thisPeriod(offset = 0): string {
  const d = new Date();
  d.setMonth(d.getMonth() + offset, 1);
  return `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, '0')}`;
}

export function daysUntil(isoDate: string): number {
  const d = new Date(isoDate + 'T00:00:00').getTime();
  const t = new Date(todayIso() + 'T00:00:00').getTime();
  return Math.round((d - t) / 86400000);
}

export function saveBlob(blob: Blob, name: string): void {
  const url = URL.createObjectURL(blob);
  const a = document.createElement('a');
  a.href = url; a.download = name; a.click();
  setTimeout(() => URL.revokeObjectURL(url), 2000);
}
