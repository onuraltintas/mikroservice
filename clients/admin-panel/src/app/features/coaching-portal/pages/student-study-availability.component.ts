import { coachingFeedback, coachingToaster } from '../coaching-feedback';
import { CommonModule } from '@angular/common';
import { Component, DestroyRef, ElementRef, Input, OnInit, PendingTasks, ViewChild, inject, signal, output, ChangeDetectionStrategy } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { finalize } from 'rxjs';
import { CoachingStudyPlanningService, StudyAvailability, StudyDay, StudyWindow } from '../../../core/services/coaching-study-planning.service';
import { CoachingWeeklyDraftService } from '../../../core/services/coaching-weekly-draft.service';
import { cardsOutsideAvailability } from './weekly-availability';

interface AvailabilityRow { day: StudyDay; start: string; end: string; endOfDay: boolean }

@Component({
  selector: 'app-student-study-availability',
  standalone: true,
  imports: [CommonModule, FormsModule, RouterLink],
  templateUrl: './student-study-availability.component.html',
  changeDetection: ChangeDetectionStrategy.Eager,
  styleUrl: './student-study-plans.component.scss'
})
export class StudentStudyAvailabilityComponent implements OnInit {
  private readonly toaster = coachingToaster();
  readonly saved = output<void>();
  private readonly service = inject(CoachingStudyPlanningService);
  private readonly destroyRef = inject(DestroyRef);
  private readonly weekly = inject(CoachingWeeklyDraftService);
  private readonly pendingTasks = inject(PendingTasks);
  /** Paket H5: how many weekly cards the last saved study times leave outside (0: nothing to say). The cards are never changed here. */
  readonly outsideCards = signal(0);
  /** Paket H5: false where the editor is embedded in the plan wizard, which shows its own guidance. */
  @Input() showOutsideNotice = true;
  @ViewChild('successNotice') private successNotice?: ElementRef<HTMLElement>;
  @ViewChild('heading') private heading?: ElementRef<HTMLElement>;
  private lastSaved: StudyAvailability | null = null;
  readonly loading = signal(false);
  readonly saving = signal(false);
  readonly ready = signal(false);
  readonly error = signal<string | null>(null);
  readonly success = signal<string | null>(null);
  /** E4 #24: the row and field the last save attempt refused (marked next to the field). */
  readonly invalidField = signal<{ row: AvailabilityRow; field: 'start' | 'end' } | null>(null);
  readonly days: { value: StudyDay; label: string }[] = [
    { value: 'Monday', label: 'Pazartesi' }, { value: 'Tuesday', label: 'Salı' },
    { value: 'Wednesday', label: 'Çarşamba' }, { value: 'Thursday', label: 'Perşembe' },
    { value: 'Friday', label: 'Cuma' }, { value: 'Saturday', label: 'Cumartesi' }, { value: 'Sunday', label: 'Pazar' }
  ];
  version: number | null = null;
  /** E3 #34: every study time is Türkiye time (the server ignores the zone; an older API still expects the field). */
  readonly timeZoneId = 'Europe/Istanbul';
  rows: AvailabilityRow[] = [];
  dirty = false;

  ngOnInit() { this.load(); }

  load() {
    if (this.loading() || this.saving()) return;
    if (this.dirty) { this.error.set('Önce değişiklikleri kaydet veya değişikliklerden vazgeç.'); return; }
    this.loading.set(true);
    this.ready.set(false);
    this.error.set(null);
    this.success.set(null);
    this.service.getAvailability().pipe(takeUntilDestroyed(this.destroyRef), finalize(() => this.loading.set(false)))
      .subscribe({
        next: preferences => { this.apply(preferences); this.ready.set(true); },
        error: error => {
          if (error?.status === 404) { this.apply(null); this.ready.set(true); }
          else this.showError(error, 'Çalışma saatleri yüklenemedi. Kaydetmeden önce yeniden yükle.');
        }
      });
  }

  dayLabel(day: StudyDay) { return this.days.find(x => x.value === day)?.label ?? day; }
  /** F2 #28: what the last "Hafta içi her gün" / "Hafta sonu" did. */
  readonly copyNote = signal<string | null>(null);
  private static readonly weekdays: StudyDay[] = ['Monday', 'Tuesday', 'Wednesday', 'Thursday', 'Friday'];
  private static readonly weekend: StudyDay[] = ['Saturday', 'Sunday'];

  /**
   * F2 #28: copies a range to every weekday or to the weekend. A day that already has the same range is left as it is; a day
   * whose ranges would overlap is skipped and named, so nothing that was entered is changed.
   */
  copyRow(index: number, target: 'weekdays' | 'weekend') {
    const source = this.rows[index];
    if (!source || !this.ready() || this.saving()) return;
    const start = this.minute(source.start); const end = source.endOfDay ? 1440 : this.minute(source.end);
    if (!Number.isFinite(start) || !Number.isFinite(end) || end <= start) { this.copyNote.set('Önce bu aralığın saatlerini düzelt.'); return; }
    const added: AvailabilityRow[] = []; const skipped: string[] = []; let full = false;
    for (const day of target === 'weekdays' ? StudentStudyAvailabilityComponent.weekdays : StudentStudyAvailabilityComponent.weekend) {
      const same = this.rows.filter(row => row.day === day && row !== source);
      if (day === source.day || same.some(row => this.minute(row.start) === start && (row.endOfDay ? 1440 : this.minute(row.end)) === end)) continue;
      if (same.some(row => this.minute(row.start) < end && start < (row.endOfDay ? 1440 : this.minute(row.end)))) { skipped.push(this.dayLabel(day)); continue; }
      if (this.rows.length + added.length >= 42) { full = true; break; }
      added.push({ day, start: source.start, end: source.end, endOfDay: source.endOfDay });
    }
    if (added.length) { this.rows = [...this.rows, ...added]; this.dirty = true; }
    const range = `${source.start}–${source.endOfDay ? '24:00' : source.end}`;
    const notes = [added.length ? `${range} ${target === 'weekdays' ? 'hafta içi günlere' : 'hafta sonuna'} eklendi; kaydetmeyi unutma.` : skipped.length || full ? `${range} bu günlere eklenmedi.` : `${range} bu günlerde zaten var.`];
    if (skipped.length) notes.push(`${skipped.join(', ')}: ${skipped.length > 1 ? 'o günlerde' : 'o gün'} bu saatlerle çakışan bir aralık var.`);
    if (full) notes.push('En fazla 42 saat aralığı eklenebilir.');
    this.copyNote.set(notes.join(' '));
  }

  addRow() {
    if (!this.ready() || this.saving() || this.rows.length >= 42) return;
    this.rows = [...this.rows, { day: 'Monday', start: '17:00', end: '18:00', endOfDay: false }];
    this.dirty = true;
  }

  removeRow(index: number) {
    if (this.saving() || !this.ready()) return;
    this.rows = this.rows.filter((_, i) => i !== index);
    this.dirty = true;
  }

  discardChanges() {
    if (this.saving() || this.loading()) return;
    this.apply(this.lastSaved);
    this.error.set(null); this.copyNote.set(null);
    this.success.set(null);
  }

  weeklyMinutes() {
    return this.days.reduce((total, day) => {
      const ranges = this.rows.filter(row => row.day === day.value)
        .map(row => ({ start: this.minute(row.start), end: row.endOfDay ? 1440 : this.minute(row.end) }))
        .filter(row => Number.isFinite(row.start) && Number.isFinite(row.end) && row.end > row.start)
        .sort((a, b) => a.start - b.start);
      let lastEnd = 0;
      for (const range of ranges) {
        total += Math.max(0, range.end - Math.max(lastEnd, range.start));
        lastEnd = Math.max(lastEnd, range.end);
      }
      return total;
    }, 0);
  }

  /** E4 #24: every attempt clears the previous message; a refused row is marked next to its field (the form is novalidate). */
  save() {
    if (!this.ready() || this.saving() || this.loading()) return;
    this.error.set(null); this.success.set(null); this.invalidField.set(null); this.copyNote.set(null); this.outsideCards.set(0);
    let windows: StudyWindow[];
    try { windows = this.validatedWindows(); }
    catch (error) { this.error.set(`Çalışma saatlerin kaydedilmedi. ${error instanceof Error ? error.message : 'Çalışma saatlerini kontrol et.'}`); return; }
    this.saving.set(true);
    this.service.saveAvailability({ expectedVersion: this.version, timeZoneId: this.timeZoneId, windows })
      .pipe(takeUntilDestroyed(this.destroyRef), finalize(() => this.saving.set(false)))
      .subscribe({ next: preferences => { this.apply(preferences); this.success.set('Çalışma saatlerin kaydedildi. Aktif planın değişmedi.'); this.saved.emit(); this.checkWeeklyCards(preferences.windows); },
        error: error => this.showError(error, 'Çalışma saatleri kaydedilemedi. Değişikliklerin ekranda korundu.') });
  }

  /** Paket H5: focus moves to the saved message (or the heading), so it does not fall to the page when the buttons go. */
  dismissOutside() { this.outsideCards.set(0); (this.successNotice ?? this.heading)?.nativeElement.focus(); }

  /** Paket H5: counts the weekly cards outside the new study times. A failure only means there is nothing to say. */
  private checkWeeklyCards(windows: StudyWindow[]) {
    if (!this.showOutsideNotice) return;
    this.weekly.get().pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: page => {
        // H5 verification: the text is cleared and set again on the next tick, so the same count after another save is read out again.
        const count = cardsOutsideAvailability(page.draft?.slots ?? [], windows).length, done = this.pendingTasks.add();
        this.outsideCards.set(0);
        setTimeout(() => { this.outsideCards.set(count); done(); });
      },
      error: () => this.outsideCards.set(0)
    });
  }

  async canLeavePage() {
    if (this.saving()) { this.error.set('Kaydetme işleminin tamamlanmasını bekle.'); return false; }
    return !this.dirty || (typeof window !== 'undefined' && await this.toaster.confirm('Kaydedilmemiş çalışma saatlerin var. Değişikliklerden vazgeçerek ayrılmak istiyor musun?'));
  }

  private validatedWindows(): StudyWindow[] {
    if (this.rows.length > 42) throw new Error('En fazla 42 saat aralığı eklenebilir.');
    const windows = this.rows.map(row => ({ day: row.day, startMinute: this.minute(row.start), endMinute: row.endOfDay ? 1440 : this.minute(row.end) }));
    const wrong = windows.findIndex(row => !this.days.some(day => day.value === row.day) || !Number.isFinite(row.startMinute)
      || !Number.isFinite(row.endMinute) || row.endMinute <= row.startMinute);
    if (wrong >= 0) {
      this.invalidField.set({ row: this.rows[wrong], field: Number.isFinite(windows[wrong].startMinute) ? 'end' : 'start' });
      throw new Error('Gün ve saatleri kontrol et. Bitiş saati başlangıçtan sonra olmalıdır.');
    }
    for (const day of this.days) {
      const sorted = windows.map((row, index) => ({ ...row, index })).filter(row => row.day === day.value).sort((a, b) => a.startMinute - b.startMinute);
      const overlap = sorted.find((row, index) => index > 0 && row.startMinute < sorted[index - 1].endMinute);
      if (overlap) { this.invalidField.set({ row: this.rows[overlap.index], field: 'start' }); throw new Error(`${day.label} günündeki saat aralıkları çakışıyor.`); }
    }
    return windows;
  }

  private minute(time: string): number {
    if (!/^([01]\d|2[0-3]):[0-5]\d$/.test(time)) return NaN;
    const [hour, minute] = time.split(':').map(Number);
    return hour * 60 + minute;
  }

  /** E4 review: keyed by the row itself, so removing a row above it keeps the mark on the right one. */
  isInvalid(row: AvailabilityRow, field: 'start' | 'end') { const wrong = this.invalidField(); return wrong?.row === row && wrong.field === field ? 'true' : null; }

  private clock(minute: number) { return `${String(Math.floor(minute / 60)).padStart(2, '0')}:${String(minute % 60).padStart(2, '0')}`; }

  private apply(preferences: StudyAvailability | null) {
    this.lastSaved = preferences;
    this.version = preferences?.version ?? null;
    this.rows = (preferences?.windows ?? []).map(row => ({ day: row.day, start: this.clock(row.startMinute),
      end: row.endMinute === 1440 ? '00:00' : this.clock(row.endMinute), endOfDay: row.endMinute === 1440 }));
    this.dirty = false;
  }

  private showError(error: unknown, fallback: string) {
    const response = error as { status?: number; error?: { message?: unknown } };
    const message = response?.error?.message;
    this.error.set(typeof message === 'string' ? message : fallback);
    if (response?.status === 409) this.error.update(value => `${value} Değişikliklerin korundu; güncel kaydı yüklemek için önce değişikliklerden vazgeçip yeniden yükle.`);
  }
  private readonly feedback = coachingFeedback(this.success, this.error);
}
