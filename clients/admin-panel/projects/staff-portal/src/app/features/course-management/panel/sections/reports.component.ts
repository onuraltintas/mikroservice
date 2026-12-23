import { saveCsvAsXlsx, saveXlsx } from '../../../../../../../../src/app/shared/spreadsheet';
import { Component, inject, signal, ChangeDetectionStrategy } from '@angular/core';
import { NgTemplateOutlet } from '@angular/common';
import { FormsModule } from '@angular/forms';
import {
  CourseManagementService, CourseReportTable, buildCourseAssignmentProgressReport, buildCourseFinanceSummaryCsv,
  buildCourseFinanceWorkspaceReport, buildCourseLessonAttendanceReport, buildCourseReportCsv,
  buildCourseReceivablesReport, buildCourseStudentRosterReport, courseCollectionsPdf, courseCollectionsRows, courseFinanceSummaryPdf,
  courseProfitPdf, courseProfitRows,
  courseReportFileName, courseReportPdf, courseReportPeriod
} from '../../course-management.service';
import { CoursePanelApi, saveBlob } from '../panel-api.service';
import { CoursePanelState, problemText, problemTextAsync } from '../panel-state';

type ReportId = 'students' | 'attendance' | 'homework' | 'collections' | 'profit' | 'finance' | 'receivables' | 'debts';
/** `period`: the report covers the days chosen in "Rapor dönemi". */
const REPORTS: { id: ReportId; title: string; text: string; ownerOnly: boolean; period?: boolean }[] = [
  { id: 'students', title: 'Öğrenci listesi', text: 'Etkin ve arşivdeki öğrenciler. E-posta ve telefon dosyaya yazılmaz.', ownerOnly: false },
  { id: 'attendance', title: 'Ders ve yoklama', text: 'Son 7 gün ile önümüzdeki 30 gündeki dersler ve her öğrencinin yoklaması.', ownerOnly: false },
  { id: 'homework', title: 'Ödev durumu', text: 'Verilen ödevler ve kaç öğrenciye verildiği.', ownerOnly: false },
  { id: 'receivables', title: 'Açık alacaklar', text: 'Son günü ne olursa olsun ödenmemiş bütün taksitler ve toplamı.', ownerOnly: true },
  { id: 'debts', title: 'Borç ve paket durumu', text: 'Geciken ve önümüzdeki 30 gündeki taksitler, kalan paket hakları.', ownerOnly: true },
  { id: 'collections', title: 'Tahsilat raporu', text: 'Aylara, kurslara ve yönteme göre tahsilat, ödemelerin tek tek listesi.', ownerOnly: true, period: true },
  { id: 'profit', title: 'Net kazanç raporu', text: 'Alınan ödemeler eksi giderler; aylara ve gider kategorilerine göre.', ownerOnly: true, period: true },
  { id: 'finance', title: 'Tahsilat özeti', text: 'Toplam borç, tahsilat, bakiye ve yönteme göre tahsilat.', ownerOnly: true, period: true }
];
const PERIODS = [
  { id: 'thisMonth', label: 'Bu ay' }, { id: 'lastMonth', label: 'Geçen ay' }, { id: 'last3Months', label: 'Son 3 ay' },
  { id: 'thisYear', label: 'Bu yıl' }, { id: 'lastYear', label: 'Geçen yıl' }
] as const;

/** Raporlar: the same tables as Excel (.xlsx) or server-rendered PDF (.pdf). */
@Component({
  selector: 'course-reports-section',
  standalone: true,
  imports: [FormsModule, NgTemplateOutlet],
  styleUrl: '../panel.scss',
  changeDetection: ChangeDetectionStrategy.Eager,
  template: `
    <header class="page-head"><div><h1>Raporlar</h1><p>Raporları Excel ya da PDF olarak indirin.</p></div></header>
    @if (error()) { <p class="alert" role="alert">{{ error() }}</p> }
    <div class="kpis">
      @for (report of visible(false); track report.id) { <ng-container [ngTemplateOutlet]="card" [ngTemplateOutletContext]="{ $implicit: report }" /> }
    </div>
    @if (state.isOwner()) {
      <section class="card" aria-labelledby="period-title" style="margin: 20px 0">
        <div class="card-head"><h2 id="period-title">Rapor dönemi</h2><span class="muted">Aşağıdaki raporlar bu tarihleri kapsar.</span></div>
        <div class="filters">
          <label class="field">Dönem<select [ngModel]="preset" (ngModelChange)="choose($event)">
            @for (item of periods; track item.id) { <option [value]="item.id">{{ item.label }}</option> }
            <option value="">Tarih seç</option></select></label>
          <label class="field">Başlangıç<input type="date" [(ngModel)]="from" (ngModelChange)="preset = ''"></label>
          <label class="field">Bitiş<input type="date" [(ngModel)]="to" (ngModelChange)="preset = ''"></label>
        </div>
        @if (!periodValid()) { <p class="alert" role="alert" style="margin: 0 20px 16px">Başlangıç ve bitiş tarihini seçin; bitiş başlangıçtan önce olamaz.</p> }
      </section>
      <div class="kpis">
        @for (report of visible(true); track report.id) { <ng-container [ngTemplateOutlet]="card" [ngTemplateOutletContext]="{ $implicit: report }" /> }
      </div>
    }
    <ng-template #card let-report>
      <section class="card card-pad stack" style="gap: 10px">
        <h2>{{ report.title }}</h2>
        <p class="muted" style="margin: 0">{{ report.text }}</p>
        <div class="actions">
          <button type="button" class="btn-secondary btn-small" (click)="csv(report.id)" [disabled]="busy() || (report.period && !periodValid())">Excel indir</button>
          <button type="button" class="btn-secondary btn-small" (click)="pdf(report.id)" [disabled]="busy() || (report.period && !periodValid())">PDF indir</button>
        </div>
      </section>
    </ng-template>
  `
})
export class ReportsSectionComponent {
  readonly state = inject(CoursePanelState);
  private readonly service = inject(CourseManagementService);
  private readonly api = inject(CoursePanelApi);
  readonly busy = signal(false);
  readonly error = signal('');
  readonly periods = PERIODS;
  preset: (typeof PERIODS)[number]['id'] | '' = 'thisMonth';
  from = courseReportPeriod('thisMonth').from;
  to = courseReportPeriod('thisMonth').to;
  visible(period: boolean) { return REPORTS.filter(report => !!report.period === period && (this.state.isOwner() || !report.ownerOnly)); }
  periodValid(): boolean { return !!this.from && !!this.to && this.from <= this.to; }
  choose(id: (typeof PERIODS)[number]['id'] | ''): void {
    this.preset = id;
    if (id) ({ from: this.from, to: this.to } = courseReportPeriod(id));
  }
  private period() { return { from: this.from, to: this.to }; }

  private async table(id: ReportId): Promise<CourseReportTable> {
    const workspace = this.state.id();
    switch (id) {
      case 'students': return buildCourseStudentRosterReport(await this.service.getStudentRosterForReport(workspace));
      case 'attendance': return buildCourseLessonAttendanceReport(await this.service.getLessonAttendanceForReport(workspace), id => this.state.teacherName(id));
      case 'homework': return buildCourseAssignmentProgressReport(await this.service.getAssignmentProgressForReport(workspace),
        groupId => this.state.allGroups().find(group => group.id === groupId)?.name ?? '', id => this.state.teacherName(id));
      case 'receivables': return buildCourseReceivablesReport(await this.service.getReceivablesForReport(workspace));
      default: return buildCourseFinanceWorkspaceReport(await this.service.getFinanceWorkspaceReport(workspace));
    }
  }

  /** 07.12.2026: reports are saved as Excel (.xlsx); the CSV text the builders write is turned into a workbook. */
  private download(content: string, name: string): void {
    void saveCsvAsXlsx(content, `${name}.xlsx`);
  }

  async csv(id: ReportId): Promise<void> {
    this.busy.set(true); this.error.set('');
    try {
      const name = this.state.workspace()?.name ?? 'kurs';
      if (id === 'finance') this.download(buildCourseFinanceSummaryCsv(await this.service.getFinanceSummary(this.state.id(), this.period())), courseReportFileName('Tahsilat özeti'));
      else if (id === 'collections')
        saveXlsx(courseCollectionsRows(await this.service.getCollectionsReport(this.state.id(), this.period())), `${courseReportFileName('Tahsilat raporu')}.xlsx`, 'Tahsilat');
      else if (id === 'profit')
        saveXlsx(courseProfitRows(await this.service.getProfitReport(this.state.id(), this.period())), `${courseReportFileName('Net kazanç raporu')}.xlsx`, 'Net kazanç');
      else {
        const table = await this.table(id);
        this.download(buildCourseReportCsv(name, table), courseReportFileName(table.title));
      }
    } catch (error) { this.error.set(problemText(error, 'Rapor hazırlanamadı.')); }
    finally { this.busy.set(false); }
  }

  async pdf(id: ReportId): Promise<void> {
    this.busy.set(true); this.error.set('');
    try {
      const doc = id === 'finance'
        ? courseFinanceSummaryPdf(await this.service.getFinanceSummary(this.state.id(), this.period()))
        : id === 'collections' ? courseCollectionsPdf(await this.service.getCollectionsReport(this.state.id(), this.period()))
          : id === 'profit' ? courseProfitPdf(await this.service.getProfitReport(this.state.id(), this.period()))
            : courseReportPdf(await this.table(id));
      const fileName = `${courseReportFileName(doc.title)}.pdf`;
      const blob = await this.api.downloadPdf(this.state.id(), { ...doc, fileName });
      saveBlob(blob, fileName);
    } catch (error) { this.error.set(await problemTextAsync(error, 'PDF hazırlanamadı.')); }
    finally { this.busy.set(false); }
  }
}
