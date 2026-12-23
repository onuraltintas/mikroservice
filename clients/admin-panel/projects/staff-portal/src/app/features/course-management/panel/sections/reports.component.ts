import { saveCsvAsXlsx } from '../../../../../../../../src/app/shared/spreadsheet';
import { Component, inject, signal, ChangeDetectionStrategy } from '@angular/core';
import {
  CourseManagementService, CourseReportTable, buildCourseAssignmentProgressReport, buildCourseFinanceSummaryCsv,
  buildCourseFinanceWorkspaceReport, buildCourseLessonAttendanceReport, buildCourseReportCsv,
  buildCourseStudentRosterReport, courseFinanceSummaryPdf, courseReportFileName, courseReportPdf
} from '../../course-management.service';
import { CoursePanelApi, saveBlob } from '../panel-api.service';
import { CoursePanelState, problemText, problemTextAsync } from '../panel-state';

type ReportId = 'students' | 'attendance' | 'homework' | 'debts' | 'finance';
const REPORTS: { id: ReportId; title: string; text: string; ownerOnly: boolean }[] = [
  { id: 'students', title: 'Öğrenci listesi', text: 'Etkin ve arşivdeki öğrenciler. E-posta ve telefon dosyaya yazılmaz.', ownerOnly: false },
  { id: 'attendance', title: 'Ders ve yoklama', text: 'Son 7 gün ile önümüzdeki 30 gündeki dersler ve her öğrencinin yoklaması.', ownerOnly: false },
  { id: 'homework', title: 'Ödev durumu', text: 'Verilen ödevler ve kaç öğrenciye verildiği.', ownerOnly: false },
  { id: 'debts', title: 'Borç ve paket durumu', text: 'Geciken ve önümüzdeki 30 gündeki taksitler, kalan paket hakları.', ownerOnly: true },
  { id: 'finance', title: 'Tahsilat özeti', text: 'Toplam borç, tahsilat, bakiye ve yönteme göre tahsilat.', ownerOnly: true }
];

/** Raporlar: the same tables as Excel (.xlsx) or server-rendered PDF (.pdf). */
@Component({
  selector: 'course-reports-section',
  standalone: true,
  styleUrl: '../panel.scss',
  changeDetection: ChangeDetectionStrategy.Eager,
  template: `
    <header class="page-head"><div><h1>Raporlar</h1><p>Raporları Excel ya da PDF olarak indirin.</p></div></header>
    @if (error()) { <p class="alert" role="alert">{{ error() }}</p> }
    <div class="kpis">
      @for (report of visible(); track report.id) {
        <section class="card card-pad stack" style="gap: 10px">
          <h2>{{ report.title }}</h2>
          <p class="muted" style="margin: 0">{{ report.text }}</p>
          <div class="actions">
            <button type="button" class="btn-secondary btn-small" (click)="csv(report.id)" [disabled]="busy()">Excel indir</button>
            <button type="button" class="btn-secondary btn-small" (click)="pdf(report.id)" [disabled]="busy()">PDF indir</button>
          </div>
        </section>
      }
    </div>
  `
})
export class ReportsSectionComponent {
  readonly state = inject(CoursePanelState);
  private readonly service = inject(CourseManagementService);
  private readonly api = inject(CoursePanelApi);
  readonly busy = signal(false);
  readonly error = signal('');
  visible() { return REPORTS.filter(report => this.state.isOwner() || !report.ownerOnly); }

  private async table(id: ReportId): Promise<CourseReportTable> {
    const workspace = this.state.id();
    switch (id) {
      case 'students': return buildCourseStudentRosterReport(await this.service.getStudentRosterForReport(workspace));
      case 'attendance': return buildCourseLessonAttendanceReport(await this.service.getLessonAttendanceForReport(workspace), id => this.state.teacherName(id));
      case 'homework': return buildCourseAssignmentProgressReport(await this.service.getAssignmentProgressForReport(workspace),
        groupId => this.state.allGroups().find(group => group.id === groupId)?.name ?? '', id => this.state.teacherName(id));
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
      if (id === 'finance') this.download(buildCourseFinanceSummaryCsv(await this.service.getFinanceSummary(this.state.id())), courseReportFileName('Tahsilat özeti'));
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
        ? courseFinanceSummaryPdf(await this.service.getFinanceSummary(this.state.id()))
        : courseReportPdf(await this.table(id));
      const fileName = `${courseReportFileName(doc.title)}.pdf`;
      const blob = await this.api.downloadPdf(this.state.id(), { ...doc, fileName });
      saveBlob(blob, fileName);
    } catch (error) { this.error.set(await problemTextAsync(error, 'PDF hazırlanamadı.')); }
    finally { this.busy.set(false); }
  }
}
