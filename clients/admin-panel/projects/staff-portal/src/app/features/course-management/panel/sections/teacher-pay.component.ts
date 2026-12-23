import { Component, effect, inject, signal, untracked, ChangeDetectionStrategy } from '@angular/core';
import { NgTemplateOutlet } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { saveCsvAsXlsx } from '../../../../../../../../src/app/shared/spreadsheet';
import {
  CourseManagementService, TeacherPayMonth, TeacherPayRule, TeacherPayStatement, buildCourseReportCsv, buildTeacherPayReport,
  courseReportFileName, courseReportPdf, courseReportPeriod, monthName, teacherPayLineText
} from '../../course-management.service';
import { CoursePanelApi, saveBlob } from '../panel-api.service';
import { CoursePanelState, formatDate, formatDateTime, formatMoney, problemText, problemTextAsync } from '../panel-state';

const KINDS = [
  { value: 1, key: 'PerLesson', label: 'Ders başı', unit: 'Ders başı tutar (TL)', hint: 'Tamamlanan her ders için ödenir; öğrenci gelmese de sayılır.' },
  { value: 2, key: 'PerHour', label: 'Saat başı', unit: 'Saat başı tutar (TL)', hint: 'Tamamlanan derslerin süresine göre ödenir.' },
  { value: 3, key: 'Percent', label: 'Tahsilattan yüzde', unit: 'Yüzde (%)', hint: 'Öğretmenin öğrencilerinden gerçekten alınan paranın payı.' },
  { value: 4, key: 'Monthly', label: 'Sabit aylık', unit: 'Aylık tutar (TL)', hint: 'Ay ortasında başlar ya da biterse gün sayısına göre bölünür.' },
  { value: 0, key: 'None', label: 'Hakediş yok', unit: '', hint: 'Bu tarihten sonra hakediş hesaplanmaz.' }
];

/** Hakedişler (23.12.2026): how each teacher is paid, what a month comes to and what was paid. A teacher sees only their own. */
@Component({
  selector: 'course-teacher-pay-section',
  standalone: true,
  imports: [FormsModule, NgTemplateOutlet],
  styleUrl: '../panel.scss',
  changeDetection: ChangeDetectionStrategy.Eager,
  template: `
    <header class="page-head">
      <div><h1>{{ owner() ? 'Hakedişler' : 'Hakedişim' }}</h1><p>{{ owner() ? 'Öğretmenlerin aylık hakedişi ve yapılan ödemeler' : 'Aylık hakedişiniz ve size yapılan ödemeler' }}</p></div>
      @if (data(); as report) {
        <div class="actions">
          <button type="button" class="btn-secondary" (click)="excel(report)" [disabled]="busy() || !report.teachers.length">Excel indir</button>
          @if (owner()) { <button type="button" class="btn-secondary" (click)="pdf(report)" [disabled]="busy() || !report.teachers.length">PDF indir</button> }
        </div>
      }
    </header>
    @if (notice()) { <p class="notice" role="status">{{ notice() }}</p> }
    @if (error()) { <p class="alert" role="alert">{{ error() }}</p> }
    <section class="card">
      <div class="filters">
        <label class="field">Ay<input type="month" [ngModel]="month()" (ngModelChange)="choose($event)"></label>
      </div>
      @if (data(); as report) {
        @if (owner()) {
          @if (report.teachers.length) {
            <div class="table-wrap"><table>
              <thead><tr><th scope="col">Öğretmen</th><th scope="col">Hesap</th><th scope="col" class="right">Hakediş</th><th scope="col" class="right">Ödenen</th>
                <th scope="col" class="right">Kalan</th><th scope="col"><span class="sr-only">İşlem</span></th></tr></thead>
              <tbody>
                @for (row of report.teachers; track row.teacherUserId) {
                  <tr>
                    <th scope="row">{{ name(row) }} @if (!row.isActive) { <span class="badge">Ayrıldı</span> }</th>
                    <td>@for (line of row.lines; track $index) { <div>{{ lineText(line, report.month) }}</div> } @empty { <span class="muted">Kural yok</span> }</td>
                    <td class="right num">{{ money(row.earned) }}</td>
                    <td class="right num">{{ money(row.paid) }}</td>
                    <td class="right num"><strong>{{ money(row.remaining) }}</strong></td>
                    <td class="right"><button type="button" class="btn-quiet" (click)="detail.set(row)">Ayrıntı</button>
                      @if (!state.readOnly()) {
                        @if (row.isActive) { <button type="button" class="btn-quiet" (click)="openRule(row)">Kural</button> }
                        <button type="button" class="btn-secondary btn-small" (click)="openPay(row)">Öde</button>
                      }</td>
                  </tr>
                }
              </tbody>
            </table></div>
          } @else { <p class="empty">Kurumda öğretmen yok.</p> }
          @if (report.unassigned > 0 && hasPercent(report)) {
            <p class="muted" style="margin: 0; padding: 12px 20px">Bu ay alınan {{ money(report.unassigned) }} hiçbir öğretmenin öğrencisine bağlanamadı (taksite yazılmamış ödeme ya da grubu olmayan öğrenci); yüzde hesabına girmez.</p>
          }
        } @else if (report.teachers[0]; as own) {
          <div class="card-pad"><ng-container [ngTemplateOutlet]="statement" [ngTemplateOutletContext]="{ $implicit: own, month: report.month }" /></div>
        }
      }
    </section>
    @if (owner() && data(); as report) {
      <section class="card card-pad stack" style="gap: 8px; margin-top: 20px" aria-labelledby="pay-view-title">
        <h2 id="pay-view-title">Öğretmenler görsün mü?</h2>
        <label class="check"><input type="checkbox" [ngModel]="report.teachersSeePay" (ngModelChange)="setVisible($event)" [disabled]="busy() || state.readOnly()">
          Her öğretmen yalnızca kendi hakedişini, derslerini ve aldığı ödemeleri görsün</label>
      </section>
    }

    <ng-template #statement let-row let-month="month">
      <div class="stack" style="gap: 14px">
        <dl class="sums">
          <div><dt>Hakediş</dt><dd class="num">{{ money(row.earned) }}</dd></div><div><dt>Ödenen</dt><dd class="num">{{ money(row.paid) }}</dd></div>
          <div><dt>Kalan</dt><dd class="num"><strong>{{ money(row.remaining) }}</strong></dd></div>
        </dl>
        <div><h3>Hesap</h3>
          @for (line of row.lines; track $index) { <p style="margin: 4px 0">{{ lineText(line, month) }} = <strong class="num">{{ money(line.amount) }}</strong></p> }
          @empty { <p class="muted" style="margin: 4px 0">Bu ay için hakediş kuralı yok.</p> }</div>
        @if (row.payments.length) {
          <div><h3>Ödemeler</h3>@for (item of row.payments; track item.id) { <p style="margin: 4px 0">{{ day(item.paidOn) }}: <span class="num">{{ money(item.amount) }}</span></p> }</div>
        }
        @if (row.lessons.length) {
          <div><h3>Tamamlanan dersler ({{ row.lessons.length }})</h3>
            <div class="table-wrap lessons"><table>
              <thead><tr><th scope="col">Başlangıç</th><th scope="col">Ders</th><th scope="col" class="right">Süre</th></tr></thead>
              <tbody>@for (lesson of row.lessons; track $index) {
                <tr><td class="num">{{ dateTime(lesson.startsAt) }}</td><td>{{ lesson.courseName }}, {{ lesson.groupName ?? 'birebir' }}</td><td class="right num">{{ lesson.minutes }} dk</td></tr> }</tbody>
            </table></div></div>
        }
      </div>
    </ng-template>

    @if (detail(); as row) {
      <div class="dialog-backdrop" (click)="detail.set(null)">
        <section class="dialog" role="dialog" aria-modal="true" aria-labelledby="detail-title" (click)="$event.stopPropagation()" (keydown.escape)="detail.set(null)">
          <h2 id="detail-title">{{ name(row) }}, {{ monthText(month()) }}</h2>
          <ng-container [ngTemplateOutlet]="statement" [ngTemplateOutletContext]="{ $implicit: row, month: month() }" />
          @if (row.payments.length) { <p class="muted" style="margin: 0">Yanlış bir ödemeyi Giderler bölümünden düzeltebilir ya da silebilirsiniz.</p> }
          <div class="dialog-actions"><button type="button" class="btn-secondary" (click)="detail.set(null)">Kapat</button></div>
        </section>
      </div>
    }

    @if (rule(); as form) {
      <div class="dialog-backdrop" (click)="rule.set(null)">
        <section class="dialog" role="dialog" aria-modal="true" aria-labelledby="rule-title" (click)="$event.stopPropagation()" (keydown.escape)="rule.set(null)">
          <h2 id="rule-title">{{ name(form.row) }}: hakediş kuralı</h2>
          @if (dialogError()) { <p class="alert" role="alert">{{ dialogError() }}</p> }
          <div class="form-grid">
            <label class="field">Hesap türü<select [(ngModel)]="form.kind">@for (item of kinds; track item.value) { <option [ngValue]="item.value">{{ item.label }}</option> }</select></label>
            @if (form.kind) { <label class="field">{{ kind(form.kind).unit }}<input type="number" min="0.01" step="0.01" [(ngModel)]="form.rate"></label> }
            <label class="field">Geçerlilik başlangıcı<input type="date" [(ngModel)]="form.startsOn"></label>
          </div>
          <p class="muted" style="margin: 0">{{ kind(form.kind).hint }} Kural, yeni bir kural başlayana kadar geçerlidir.</p>
          @if (form.row.rules.length) {
            <div><h3>Kayıtlı kurallar</h3>
              @for (item of form.row.rules; track item.id) {
                <p style="margin: 4px 0">{{ day(item.startsOn) }} tarihinden beri: {{ ruleText(item) }} <button type="button" class="btn-quiet" (click)="removeRule(item)" [disabled]="busy()">Sil</button></p>
              }</div>
          }
          <div class="dialog-actions">
            <button type="button" class="btn-secondary" (click)="rule.set(null)">Vazgeç</button>
            <button type="button" class="btn" (click)="saveRule(form)" [disabled]="busy() || !form.startsOn || (form.kind !== 0 && !(form.rate > 0))">Kuralı kaydet</button>
          </div>
        </section>
      </div>
    }

    @if (pay(); as form) {
      <div class="dialog-backdrop" (click)="pay.set(null)">
        <section class="dialog" role="dialog" aria-modal="true" aria-labelledby="pay-title" (click)="$event.stopPropagation()" (keydown.escape)="pay.set(null)" style="max-width: 480px">
          <h2 id="pay-title">{{ name(form.row) }}: ödeme kaydet</h2>
          @if (dialogError()) { <p class="alert" role="alert">{{ dialogError() }}</p> }
          <p style="margin: 0">{{ monthText(month()) }} hakedişinden kalan {{ money(form.row.remaining) }}.</p>
          <div class="form-grid">
            <label class="field">Tutar (TL)<input type="number" min="0.01" step="0.01" [(ngModel)]="form.amount"></label>
            <label class="field">Ödeme tarihi<input type="date" [(ngModel)]="form.paidOn"></label>
          </div>
          @if (form.amount > form.row.remaining) { <p class="muted" style="margin: 0">Tutar kalandan fazla; fark avans olarak görünür.</p> }
          <p class="muted" style="margin: 0">Ödeme, Giderler'e maaş olarak yazılır ve net kazançtan düşer. Para transferi yapılmaz.</p>
          <div class="dialog-actions">
            <button type="button" class="btn-secondary" (click)="pay.set(null)">Vazgeç</button>
            <button type="button" class="btn" (click)="savePay(form)" [disabled]="busy() || !(form.amount > 0) || !form.paidOn">Ödemeyi kaydet</button>
          </div>
        </section>
      </div>
    }
  `,
  styles: `
    .sums { display: flex; flex-wrap: wrap; gap: 12px 32px; margin: 0; }
    .sums dt { color: var(--ds-muted, inherit); font-size: 14px; }
    .sums dd { margin: 0; font-size: 18px; }
    h3 { margin: 0 0 4px; font-size: 15px; }
    .lessons { max-height: 280px; overflow: auto; }
  `
})
export class TeacherPaySectionComponent {
  readonly state = inject(CoursePanelState);
  private readonly service = inject(CourseManagementService);
  private readonly api = inject(CoursePanelApi);
  readonly owner = this.state.isInstitutionOwner;
  readonly kinds = KINDS;
  readonly money = formatMoney;
  readonly dateTime = formatDateTime;
  readonly monthText = monthName;
  readonly lineText = teacherPayLineText;
  readonly month = signal(courseReportPeriod('thisMonth').from.slice(0, 7));
  readonly data = signal<TeacherPayMonth | null>(null);
  readonly detail = signal<TeacherPayStatement | null>(null);
  readonly rule = signal<{ row: TeacherPayStatement; kind: number; rate: number; startsOn: string } | null>(null);
  readonly pay = signal<{ id: string; row: TeacherPayStatement; amount: number; paidOn: string } | null>(null);
  readonly busy = signal(false);
  readonly error = signal('');
  readonly dialogError = signal('');
  readonly notice = signal('');

  constructor() { effect(() => { this.state.id(); this.state.version(); untracked(() => void this.load()); }); }

  name(row: TeacherPayStatement): string { return row.teacherName ?? 'Adı girilmemiş'; }
  day(value: string): string { return formatDate(`${value}T12:00:00+03:00`); }
  kind(value: number) { return KINDS.find(item => item.value === value)!; }
  ruleText(rule: TeacherPayRule): string {
    const kind = KINDS.find(item => item.key === rule.kind)!;
    return rule.kind === 'None' ? kind.label : rule.kind === 'Percent' ? `${kind.label} (%${rule.rate})` : `${kind.label}, ${formatMoney(rule.rate)}`;
  }
  hasPercent(report: TeacherPayMonth): boolean { return report.teachers.some(row => row.lines.some(line => line.kind === 'Percent')); }
  choose(value: string): void { if (/^\d{4}-\d{2}$/.test(value)) { this.month.set(value); void this.load(); } }

  async load(): Promise<void> {
    const id = this.state.id(), month = this.month();
    if (!id) return;
    try {
      const report = this.owner() ? await this.service.getTeacherPay(id, month)
        : { month, teachersSeePay: true, unassigned: 0, teachers: [(await this.service.getMyPay(id, month)).statement] };
      if (month !== this.month()) return; // Another month was chosen meanwhile.
      this.data.set(report); this.error.set('');
    } catch (error) { this.data.set(null); this.error.set(problemText(error, 'Hakedişler yüklenemedi.')); }
  }

  openRule(row: TeacherPayStatement): void {
    this.dialogError.set('');
    const last = [...row.rules].reverse().find(item => item.kind !== 'None');
    this.rule.set({ row, kind: KINDS.find(item => item.key === last?.kind)?.value ?? 1, rate: last?.rate ?? 0, startsOn: `${this.month()}-01` });
  }
  openPay(row: TeacherPayStatement): void {
    this.dialogError.set('');
    this.pay.set({ id: crypto.randomUUID(), row, amount: Math.max(0, row.remaining), paidOn: courseReportPeriod('thisMonth').to });
  }

  async saveRule(form: { row: TeacherPayStatement; kind: number; rate: number; startsOn: string }): Promise<void> {
    await this.run(async () => {
      await this.service.setTeacherPayRule(this.state.id(), form.row.teacherUserId, { kind: form.kind, rate: form.kind ? form.rate : 0, startsOn: form.startsOn });
      this.rule.set(null); this.notice.set(`${this.name(form.row)} için hakediş kuralı kaydedildi.`);
    });
  }
  async removeRule(item: TeacherPayRule): Promise<void> {
    await this.run(async () => {
      await this.service.removeTeacherPayRule(this.state.id(), item.id);
      this.rule.set(null); this.notice.set('Hakediş kuralı silindi.');
    });
  }
  async savePay(form: { id: string; row: TeacherPayStatement; amount: number; paidOn: string }): Promise<void> {
    await this.run(async () => {
      await this.service.payTeacher(this.state.id(), form.row.teacherUserId, { id: form.id, month: this.month(), amount: form.amount, paidOn: form.paidOn });
      this.pay.set(null); this.notice.set(`${this.name(form.row)} için ${formatMoney(form.amount)} ödeme kaydedildi.`);
    });
  }
  async setVisible(visible: boolean): Promise<void> {
    await this.run(async () => {
      await this.service.setTeacherPayVisibility(this.state.id(), visible);
      this.notice.set(visible ? 'Öğretmenler artık kendi hakedişini görüyor.' : 'Hakedişler öğretmenlere kapatıldı.');
    }, true);
  }
  private async run(action: () => Promise<void>, onPage = false): Promise<void> {
    this.busy.set(true); this.dialogError.set('');
    try { await action(); await this.load(); }
    catch (error) { (onPage ? this.error : this.dialogError).set(problemText(error, 'Kaydedilemedi.')); }
    finally { this.busy.set(false); }
  }

  excel(report: TeacherPayMonth): void {
    const table = buildTeacherPayReport(report);
    void saveCsvAsXlsx(buildCourseReportCsv(this.state.workspace()?.name ?? 'kurs', table), `${courseReportFileName(table.title)}.xlsx`);
  }
  async pdf(report: TeacherPayMonth): Promise<void> {
    this.busy.set(true); this.error.set('');
    try {
      const doc = courseReportPdf(buildTeacherPayReport(report));
      const fileName = `${courseReportFileName(doc.title)}.pdf`;
      saveBlob(await this.api.downloadPdf(this.state.id(), { ...doc, fileName }), fileName);
    } catch (error) { this.error.set(await problemTextAsync(error, 'PDF hazırlanamadı.')); }
    finally { this.busy.set(false); }
  }
}
