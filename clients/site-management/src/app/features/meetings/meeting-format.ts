import { MeetingKind, MeetingStatus } from '../../core/models';

const TZ = 'Europe/Istanbul';

/** "04.01.2027 Pazartesi 19:00" in Turkey time. */
export function meetingWhen(iso: string | null | undefined): string {
  if (!iso) return '';
  const d = new Date(iso);
  const day = d.toLocaleDateString('tr-TR', { timeZone: TZ, day: '2-digit', month: '2-digit', year: 'numeric' });
  const weekday = d.toLocaleDateString('tr-TR', { timeZone: TZ, weekday: 'long' });
  const time = d.toLocaleTimeString('tr-TR', { timeZone: TZ, hour: '2-digit', minute: '2-digit' });
  return `${day} ${weekday} ${time}`;
}

/** An ISO time as the value of a datetime-local input, in Turkey time (UTC+3 all year). */
export function toLocalInput(iso: string | null | undefined): string {
  if (!iso) return '';
  const d = new Date(new Date(iso).getTime() + 3 * 3600_000);
  return d.toISOString().slice(0, 16);
}

/** A datetime-local value read as Turkey time. */
export function fromLocalInput(value: string | null | undefined): string | null {
  return value ? `${value.length === 16 ? value + ':00' : value}+03:00` : null;
}

export function kindText(kind: MeetingKind): string { return kind === MeetingKind.Extraordinary ? 'Olağanüstü' : 'Olağan'; }

export function statusText(status: MeetingStatus): string {
  switch (status) {
    case MeetingStatus.Called: return 'Çağrı gönderildi';
    case MeetingStatus.Held: return 'Toplantı yapıldı';
    case MeetingStatus.Closed: return 'Kararlar yayımlandı';
    default: return 'Taslak';
  }
}

export function statusChip(status: MeetingStatus): string {
  switch (status) {
    case MeetingStatus.Called: return 'chip-info';
    case MeetingStatus.Held: return 'chip-warning';
    case MeetingStatus.Closed: return 'chip-success';
    default: return '';
  }
}
