// 15.12.2026: student age in full years (Turkey date) and Turkish dd.MM.yyyy birth-date formatting.

const ISO_DATE = /^(\d{4})-(\d{2})-(\d{2})$/;

/** Full years completed as of today's date in Turkey (UTC+3). Returns null for missing, invalid or future dates. */
export function ageOf(birthDate: string | null | undefined, today = new Date()): number | null {
  const match = birthDate?.trim().match(ISO_DATE);
  if (!match) return null;
  const year = Number(match[1]);
  const month = Number(match[2]);
  const day = Number(match[3]);
  if (month < 1 || month > 12 || day < 1 || day > 31) return null;
  const tr = new Date(today.getTime() + 3 * 3_600_000);
  let age = tr.getUTCFullYear() - year;
  if (tr.getUTCMonth() + 1 < month || (tr.getUTCMonth() + 1 === month && tr.getUTCDate() < day)) age--;
  return age >= 0 ? age : null;
}

/** Formats an ISO date ("2015-03-14") as Turkish "14.03.2015"; returns empty string when missing or invalid. */
export function formatBirthDate(iso: string | null | undefined): string {
  const match = iso?.trim().match(ISO_DATE);
  return match ? `${match[3]}.${match[2]}.${match[1]}` : '';
}
