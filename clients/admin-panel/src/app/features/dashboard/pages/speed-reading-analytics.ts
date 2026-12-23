import { speedReadingReportLabel } from '../../../../../../shared/utils/speed-reading-report-labels';
import { CommonModule, isPlatformBrowser } from '@angular/common';
import { A11yModule } from '@angular/cdk/a11y';
import { Component, HostListener, OnDestroy, OnInit, PLATFORM_ID, computed, inject, signal, ChangeDetectionStrategy } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { MatAutocompleteModule, MatAutocompleteSelectedEvent } from '@angular/material/autocomplete';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatInputModule } from '@angular/material/input';
import { ActivatedRoute } from '@angular/router';
import { Observable, Subscription, finalize, forkJoin, map, switchMap } from 'rxjs';
import { AuthService } from '../../../core/auth/auth.service';
import { ADMIN_PERMISSIONS } from '../../../core/auth/permissions';
import { ToasterService } from '../../../core/services/toaster.service';
import { IdentityService, SpeedReadingTeacherDirectoryItem } from '../../../core/services/identity.service';
import {
  AdminContentAnalysisAnalytics,
  AdminAnalyticsChartData,
  AdminInstitutionAnalytics,
  AdminPlatformUsageAnalytics,
  AdminStudentProgressDetails,
  AdminStudentProgressSummary,
  AdminSystemHealthAnalytics,
  SpeedReadingAdminService,
  SpeedReadingProgramAnalytics,
  SpeedReadingPage,
  SpeedReadingTeacherAssignmentAnalytics,
  SpeedReadingTeacherClassOverviewAnalytics,
  SpeedReadingTeacherContentAnalysisAnalytics,
  SpeedReadingTeacherTimeProgressAnalytics
} from '../../../core/services/speed-reading-admin.service';

type SpeedReadingAnalyticsTab = 'platform' | 'content' | 'health' | 'institutions' | 'programs' | 'progress' | 'teacher';

interface TeacherGroup {
  institutionName: string;
  teachers: SpeedReadingTeacherDirectoryItem[];
}

export interface DailyPlatformMetricRow {
  date: string;
  activeUsers: number;
  activities: number;
}

import { AdminBarsComponent, AdminPart, AdminPoint, AdminRingComponent, AdminTone, AdminTrendComponent } from '../../../shared/components/admin-charts';

const shortDay = new Intl.DateTimeFormat('tr-TR', { day: 'numeric', month: 'short' });
/** Analytics chart rows → chart points with a short Turkish day label. */
export function analyticsChartPoints(rows: AdminAnalyticsChartData[] | undefined): AdminPoint[] {
  return (rows ?? []).map(row => {
    const date = new Date(row.name);
    return { label: Number.isNaN(date.getTime()) ? row.name : shortDay.format(date), value: row.series[0]?.value ?? 0 };
  });
}

export function combineDailyPlatformMetrics(
  data: Pick<AdminPlatformUsageAnalytics, 'dailyActiveUsers' | 'activityVolume'>
): DailyPlatformMetricRow[] {
  const rows = new Map<string, DailyPlatformMetricRow>();
  const rowFor = (date: string): DailyPlatformMetricRow => {
    const existing = rows.get(date);
    if (existing) return existing;
    const row = { date, activeUsers: 0, activities: 0 };
    rows.set(date, row);
    return row;
  };
  const valueFor = (item: AdminAnalyticsChartData): number => item.series[0]?.value ?? 0;

  for (const item of data.dailyActiveUsers ?? []) rowFor(item.name).activeUsers = valueFor(item);
  for (const item of data.activityVolume ?? []) rowFor(item.name).activities = valueFor(item);

  return [...rows.values()].sort((left, right) => left.date.localeCompare(right.date));
}

export function progressStudentLabel(progress: AdminStudentProgressSummary): string {
  return progress.studentName?.trim() || 'Öğrenci profili';
}

/** H22: the program day (1–program length) a student is on, instead of the weekday. */
export function programDayLabel(value: { programDay?: number | null; totalDays?: number | null }): string {
  const day = value.programDay ?? 0;
  if (day <= 0) return '—';
  return value.totalDays && value.totalDays > 0 ? `${day} / ${value.totalDays}` : `${day}`;
}

/** H22: the local calendar day (yyyy-MM-dd) for date inputs; toISOString would use the UTC day. */
export function localIsoDate(date: Date): string {
  const pad = (value: number) => String(value).padStart(2, '0');
  return `${date.getFullYear()}-${pad(date.getMonth() + 1)}-${pad(date.getDate())}`;
}

/** H22: exercise types without measured results show "Ölçülmedi", never 0. */
export function exerciseScoreLabel(score: number | null | undefined): string {
  return score === null || score === undefined ? 'Ölçülmedi' : `%${score}`;
}

export function measurementStatusLabel(status: string): string {
  return status === 'Measured' ? 'Ölçümlü' : 'Ölçümsüz';
}

@Component({
  selector: 'app-speed-reading-analytics',
  standalone: true,
  imports: [CommonModule, FormsModule, A11yModule, MatAutocompleteModule, MatFormFieldModule, MatInputModule, AdminBarsComponent, AdminTrendComponent, AdminRingComponent],
  template: `
    <main class="space-y-6" aria-labelledby="speed-reading-analytics-title">
      <header>
        <h1 id="speed-reading-analytics-title" class="text-2xl font-bold text-(--ui-text)">Hızlı Okuma analizi ve öğrenci ilerlemeleri</h1>
        <p class="mt-2 max-w-3xl text-sm text-(--ui-text-muted)">
          Platform kullanımını, içerik performansını ve program ilerlemelerini servis tarafından hesaplanan gerçek verilerle izleyin.
          Veri bulunmayan alanlar özellikle “veri yok” olarak gösterilir.
        </p>
      </header>

      <form (ngSubmit)="applyFilters()" class="grid grid-cols-1 gap-3 rounded-xl border border-(--ui-border) bg-(--ui-surface) p-4 md:grid-cols-[1fr_1fr_auto]">
        <label class="text-sm font-medium text-(--ui-text)">Başlangıç tarihi
          <input type="date" [(ngModel)]="dateFrom" name="dateFrom" required class="mt-1 block w-full rounded-lg border border-(--ui-border) bg-transparent px-3 py-2 text-sm" />
        </label>
        <label class="text-sm font-medium text-(--ui-text)">Bitiş tarihi
          <input type="date" [(ngModel)]="dateTo" name="dateTo" required class="mt-1 block w-full rounded-lg border border-(--ui-border) bg-transparent px-3 py-2 text-sm" />
        </label>
        <button type="submit" class="self-end rounded-lg bg-(--ui-brand) px-4 py-2 text-sm font-medium text-(--ui-brand-contrast) hover:bg-(--ui-brand) disabled:opacity-50" [disabled]="loading() || !dateFrom || !dateTo">Yenile</button>
      </form>

      <nav class="ui-tab-list flex flex-wrap gap-2" aria-label="Hızlı Okuma analitik sekmeleri">
        @for (tab of tabs; track tab.value) {
          @if (tab.visible()) {
            <button type="button" (click)="selectTab(tab.value)" [attr.aria-pressed]="selectedTab() === tab.value"
              [class.bg-(--ui-brand)]="selectedTab() === tab.value" [class.text-white]="selectedTab() === tab.value"
              class="ui-tab rounded-lg border border-(--ui-border) px-3 py-2 text-sm font-medium text-(--ui-text) hover:bg-(--ui-surface-muted)">
              {{ tab.label }}
            </button>
          }
        }
      </nav>

      @if (error()) {
        <div role="alert" class="rounded-lg border border-(--ui-danger-soft) bg-(--ui-danger-soft) p-4 text-sm text-(--ui-danger)">{{ error() }}</div>
      }

      @if (selectedTab() === 'platform') {
        @if (platformUsage(); as data) {
          <section class="space-y-4" aria-labelledby="platform-title">
            <h2 id="platform-title" class="text-lg font-semibold text-(--ui-text)">Platform kullanımı</h2>
            <div class="grid grid-cols-2 gap-3 lg:grid-cols-4">
              <div class="metric-card"><span>Hızlı Okuma profili</span><strong>{{ data.totalUsers }}</strong></div>
              <div class="metric-card"><span>Aktif kullanıcı</span><strong>{{ data.activeUsers }}</strong></div>
              <div class="metric-card"><span>Okuma oturumu</span><strong>{{ data.totalReadingSessions }}</strong></div>
              <div class="metric-card"><span>Toplam aktivite</span><strong>{{ data.totalActivities }}</strong></div>
            </div>
            <div class="grid grid-cols-1 gap-4 lg:grid-cols-2">
              <div class="data-card"><h3>Kullanıcı büyümesi</h3><p class="muted">{{ data.newUserDataAvailable ? ('Bu dönemde ' + data.newUsers + ' yeni kullanıcı') : 'Kayıt tarihi verisi yok.' }}</p><p class="muted">{{ data.userGrowthRateDataAvailable ? ('Önceki döneme göre: %' + num(data.userGrowthRate)) : 'Önceki dönemde yeni kayıt olmadığı için karşılaştırma yapılamıyor.' }}</p>@if (data.userGrowth.length) { <admin-bars title="Günlük yeni kullanıcı" [points]="chartPoints(data.userGrowth)" tone="violet" /> }</div>
              <div class="data-card"><h3>Etkileşim</h3><p class="muted">Etkileşim oranı: %{{ num(data.engagementRate) }}</p><p class="muted">Elde tutma oranı: %{{ num(data.retentionRate) }}</p><p class="muted">Ortalama oturum: {{ num(data.averageSessionDuration) }} dakika</p></div>
            </div>
            <div class="data-card chart-pair">
              <admin-trend title="Günlük etkin kullanıcı" [points]="chartPoints(data.dailyActiveUsers)" tone="success" />
              <admin-bars title="Günlük etkinlik" [points]="chartPoints(data.activityVolume)" tone="info" />
            </div>
            <div class="data-card"><div class="flex items-center justify-between gap-3"><h3 class="mb-0">Günlük kullanım tablosu</h3><span class="muted">{{ data.dateFrom }} – {{ data.dateTo }}</span></div><div class="mt-3 overflow-x-auto"><table class="data-table"><thead><tr><th>Tarih</th><th>Aktif kullanıcı</th><th>Aktivite</th></tr></thead><tbody>@for (row of dailyPlatformMetrics(data); track row.date) {<tr><td>{{ row.date }}</td><td>{{ row.activeUsers }}</td><td>{{ row.activities }}</td></tr>} @empty {<tr><td colspan="3" class="empty">Günlük kullanım verisi yok.</td></tr>}</tbody></table></div></div>
            <div class="data-card"><h3>En çok kullanılan içerikler</h3><div class="overflow-x-auto"><table class="data-table"><thead><tr><th>İçerik</th><th>Tür</th><th>Kullanım</th></tr></thead><tbody>@for (item of data.popularContent; track item.title + item.type) {<tr><td>{{ item.title }}</td><td>{{ item.type }}</td><td>{{ item.usageCount }}</td></tr>} @empty {<tr><td colspan="3" class="empty">Veri yok.</td></tr>}</tbody></table></div></div>
          </section>
        }
      }

      @if (selectedTab() === 'content') {
        @if (contentAnalysis(); as data) {
          <section class="space-y-4" aria-labelledby="content-title">
            <h2 id="content-title" class="text-lg font-semibold text-(--ui-text)">İçerik analizi</h2>
            <div class="grid grid-cols-2 gap-3 lg:grid-cols-4"><div class="metric-card"><span>Egzersiz</span><strong>{{ data.totalExercises }}</strong></div><div class="metric-card"><span>Okuma metni</span><strong>{{ data.totalReadingTexts }}</strong></div><div class="metric-card"><span>Program şablonu</span><strong>{{ data.totalProgramTemplates }}</strong></div><div class="metric-card"><span>Atama</span><strong>{{ data.assignmentDataAvailable ? data.totalAssignments : 'Veri yok' }}</strong></div></div>
            <div class="grid grid-cols-1 gap-4 lg:grid-cols-2"><div class="data-card"><h3>En çok kullanılan içerikler</h3><ul class="simple-list">@for (item of data.mostUsedContent; track item.contentId) {<li><span>{{ item.title }}</span><strong>{{ item.usageCount }}</strong></li>} @empty {<li class="empty">Veri yok.</li>}</ul></div><div class="data-card"><h3>İçerik boşlukları</h3><ul class="simple-list">@for (item of data.contentGaps; track item) {<li>{{ item }}</li>} @empty {<li class="empty">Tespit edilmiş boşluk yok.</li>}</ul></div></div>
            <div class="data-card chart-pair">
              <admin-bars title="Seviyeye göre ortalama hız (kelime/dk)" [points]="levelSpeed(data.readingAnalysis)" tone="success" />
              <admin-bars title="Egzersiz türüne göre ortalama başarı" [points]="exerciseSuccess(data.exerciseAnalysis)" [percent]="true" tone="honey" />
            </div>
            <div class="data-card"><h3>Zorluk seviyesine göre okuma performansı</h3><div class="overflow-x-auto"><table class="data-table"><thead><tr><th>Seviye</th><th>Okuma</th><th>Ort. kelime/dk</th><th>Ort. anlama</th></tr></thead><tbody>@for (item of data.readingAnalysis; track item.difficultyLevel) {<tr><td>{{ item.difficultyLevel }}</td><td>{{ item.totalReads }}</td><td>{{ item.averageWpm }}</td><td>%{{ item.averageComprehension }}</td></tr>} @empty {<tr><td colspan="4" class="empty">Veri yok.</td></tr>}</tbody></table></div></div>
            <div class="data-card"><h3>Egzersiz türlerine göre başarı</h3><p class="muted">Ortalama yalnızca ölçümlü tamamlamalardan hesaplanır.</p><div class="overflow-x-auto"><table class="data-table"><thead><tr><th>Egzersiz türü</th><th>Tamamlanma</th><th>Aktif öğrenci</th><th>Ort. başarı</th></tr></thead><tbody>@for (item of data.exerciseAnalysis; track item.exerciseTypeName) {<tr><td>{{ reportLabel(item.exerciseTypeName) }}</td><td>{{ item.totalCompletions }}</td><td>{{ item.activeStudents }}</td><td>{{ exerciseScoreLabel(item.averageScore) }}</td></tr>} @empty {<tr><td colspan="4" class="empty">Veri yok.</td></tr>}</tbody></table></div></div>
          </section>
        }
      }

      @if (selectedTab() === 'health') {
        @if (systemHealth(); as data) {
          <section class="space-y-4" aria-labelledby="health-title"><h2 id="health-title" class="text-lg font-semibold text-(--ui-text)">Öğrenme performansı ve servis sağlığı</h2><div class="grid grid-cols-2 gap-3 lg:grid-cols-4"><div class="metric-card"><span>Sağlık durumu</span><strong>{{ data.healthStatus }}</strong></div><div class="metric-card"><span>Ort. kelime/dk</span><strong>{{ data.averagePlatformWpm }}</strong></div><div class="metric-card"><span>Ort. anlama</span><strong>%{{ data.averagePlatformComprehension }}</strong></div><div class="metric-card"><span>Başarı oranı</span><strong>%{{ data.successRate }}</strong></div></div><div class="data-card"><h3>Toplam ölçümler</h3><p class="muted">Tamamlanan egzersiz: {{ data.totalExercisesCompleted }}, Yanıtlanan soru: {{ data.totalQuestionsAnswered }}</p><p class="muted">{{ data.errorRateDataAvailable ? ('Hata oranı: ' + data.errorRate + '%') : 'Operasyonel hata telemetrisi bu serviste tutulmuyor.' }}</p></div><div class="data-card"><h3>Uyarılar</h3><ul class="simple-list">@for (alert of data.systemAlerts; track alert.detectedAt + alert.alertType) {<li><span>{{ alert.message }}</span><strong>{{ alert.severity }}</strong></li>} @empty {<li class="empty">{{ data.systemAlertsDataAvailable ? 'Uyarı yok.' : 'Uyarı telemetrisi mevcut değil.' }}</li>}</ul></div></section>
        }
      }

      @if (selectedTab() === 'institutions') {
        @if (institutionAnalytics(); as data) {
          <section class="space-y-4" aria-labelledby="institutions-title"><h2 id="institutions-title" class="text-lg font-semibold text-(--ui-text)">Kurum karşılaştırması</h2><div class="grid grid-cols-2 gap-3 lg:grid-cols-5"><div class="metric-card"><span>Kurum</span><strong>{{ data.totalInstitutions }}</strong></div><div class="metric-card"><span>Aktif kurum</span><strong>{{ data.activeInstitutions }}</strong></div><div class="metric-card"><span>Kullanıcı</span><strong>{{ data.totalUsers }}</strong></div><div class="metric-card"><span>Öğrenci</span><strong>{{ data.totalStudents }}</strong></div><div class="metric-card"><span>Öğretmen</span><strong>{{ data.totalTeachers }}</strong></div></div><div class="data-card"><admin-bars title="Kurumlara göre etkinlik" [points]="institutionActivity(data.institutionComparison)" tone="violet" /></div><div class="data-card"><div class="overflow-x-auto"><table class="data-table"><thead><tr><th>Kurum</th><th>Kullanıcı</th><th>Aktivite</th><th>Ort. anlama</th><th>Ort. kelime/dk</th><th>Etkileşim</th></tr></thead><tbody>@for (item of data.institutionComparison; track item.institutionId) {<tr><td>{{ item.institutionName }}</td><td>{{ item.activeUsers }} / {{ item.totalUsers }}</td><td>{{ item.totalActivities }}</td><td>{{ item.averageComprehensionDataAvailable ? ('%' + item.averageComprehension) : '—' }}</td><td>{{ item.averageWpmDataAvailable ? item.averageWpm : '—' }}</td><td>%{{ item.engagementRate }}</td></tr>} @empty {<tr><td colspan="6" class="empty">Veri yok.</td></tr>}</tbody></table></div></div></section>
        }
      }

      @if (selectedTab() === 'programs') {
        @if (programAnalytics(); as data) {
          <section class="space-y-4" aria-labelledby="programs-title"><h2 id="programs-title" class="text-lg font-semibold text-(--ui-text)">Program analitiği</h2><div class="grid grid-cols-2 gap-3 lg:grid-cols-4"><div class="metric-card"><span>Aktif öğrenci</span><strong>{{ data.platformStats.totalActiveStudents }}</strong></div><div class="metric-card"><span>Ort. başarı</span><strong>%{{ data.platformStats.averageSuccessRate }}</strong></div><div class="metric-card"><span>Ort. seri</span><strong>{{ data.platformStats.averageCurrentStreak }}</strong></div><div class="metric-card"><span>Tamamlanan egzersiz</span><strong>{{ data.platformStats.totalCompletedExercises }}</strong></div></div><div class="data-card chart-pair"><admin-ring title="Programlara göre öğrenci" unit="öğrenci" [parts]="programParts(data.programDistribution)" /><admin-trend title="Haftalık ortalama başarı" [points]="weeklyPoints(data.weeklyProgress)" [percent]="true" tone="info" /></div><div class="grid grid-cols-1 gap-4 lg:grid-cols-2"><div class="data-card"><h3>Program dağılımı</h3><ul class="simple-list">@for (item of data.programDistribution; track item.programName) {<li><span>{{ item.programName }}</span><strong>{{ item.studentCount }} (%{{ item.percentage }})</strong></li>} @empty {<li class="empty">Veri yok.</li>}</ul></div><div class="data-card"><h3>Haftalık ilerleme</h3><div class="overflow-x-auto"><table class="data-table"><thead><tr><th>Hafta</th><th>Ort. başarı</th><th>Haftanın tamamlanan günleri</th></tr></thead><tbody>@for (item of data.weeklyProgress; track item.weekNumber) {<tr><td>{{ item.weekNumber }}</td><td>%{{ item.averageProgress }}</td><td>%{{ item.completionRate }}</td></tr>} @empty {<tr><td colspan="3" class="empty">Veri yok.</td></tr>}</tbody></table></div></div></div><div class="data-card"><h3>Son öğrenci aktiviteleri</h3><div class="overflow-x-auto"><table class="data-table"><thead><tr><th>Öğrenci</th><th>Program</th><th>Program günü</th><th>Seri</th><th>Son aktivite</th></tr></thead><tbody>@for (item of data.recentStudentProgress; track item.studentEmail + item.lastActivityDate) {<tr><td>{{ item.studentName }}<div class="muted">{{ item.studentEmail }}</div></td><td>{{ item.programName }}</td><td>{{ programDayLabel(item) }}</td><td>{{ item.currentStreak }} (en uzun {{ item.longestStreak }})</td><td>{{ item.lastActivityDate | date:'dd.MM.yyyy HH:mm' }}</td></tr>} @empty {<tr><td colspan="5" class="empty">Veri yok.</td></tr>}</tbody></table></div></div></section>
        }
      }

  @if (selectedTab() === 'progress') {
        <section class="space-y-4" aria-labelledby="progress-title"><div class="flex flex-col justify-between gap-3 sm:flex-row sm:items-end"><div><h2 id="progress-title" class="text-lg font-semibold text-(--ui-text)">Öğrenci program ilerlemeleri</h2><p class="muted">Öğrencinin programdaki konumunu, tamamladığı çalışmaları ve son etkinliklerini inceleyin. Sıfırlama işlemi yalnızca ProgramManage yetkisi olan yöneticilere açıktır.</p></div><label class="text-sm font-medium text-(--ui-text)">Öğrenci ara<input [(ngModel)]="progressSearch" (ngModelChange)="searchProgress()" name="progressSearch" maxlength="100" placeholder="Ad, e-posta veya program" class="mt-1 block rounded-lg border border-(--ui-border) bg-transparent px-3 py-2 text-sm" /></label></div><div class="data-card"><div class="overflow-x-auto"><table class="data-table"><thead><tr><th>Öğrenci</th><th>Program</th><th>Program günü</th><th>Tamamlanan gün</th><th>Egzersiz</th><th>Atanma</th><th></th></tr></thead><tbody>@for (item of progressPage()?.items; track item.id) {<tr><td><div class="font-medium">{{ progressStudentLabel(item) }}</div>@if (item.studentEmail) {<div class="muted">{{ item.studentEmail }}</div>}</td><td>{{ item.programTemplateName || 'Program bilgisi yok' }}</td><td>{{ programDayLabel(item) }}</td><td>{{ item.daysCompleted }}</td><td>{{ item.exercisesCompleted }}</td><td>{{ item.assignedDate | date:'dd.MM.yyyy' }}</td><td class="flex gap-2"><button type="button" (click)="openProgress(item)" class="rounded-md border px-2 py-1 text-xs">Detay</button>@if (canResetProgress()) {<button type="button" (click)="resetProgress(item)" [disabled]="loading()" class="rounded-md border border-(--ui-warning) px-2 py-1 text-xs text-(--ui-warning)">Sıfırla</button>}@if (canDeleteStudentData()) {<button type="button" (click)="deleteStudentData(item)" [disabled]="loading()" class="rounded-md border border-(--ui-danger) px-2 py-1 text-xs text-(--ui-danger)">Kalıcı sil</button>}</td></tr>} @empty {<tr><td colspan="7" class="empty">{{ loading() ? 'Yükleniyor…' : 'İlerleme kaydı bulunamadı.' }}</td></tr>}</tbody></table></div><div class="mt-3 flex items-center justify-between text-xs text-(--ui-text-muted)"><span>Toplam {{ progressPage()?.totalCount ?? 0 }} kayıt</span><div class="flex gap-2"><button type="button" (click)="changeProgressPage(progressPageNumber - 1)" [disabled]="progressPageNumber <= 1 || loading()" class="rounded border px-2 py-1 disabled:opacity-40">Önceki</button><button type="button" (click)="changeProgressPage(progressPageNumber + 1)" [disabled]="!progressPage() || progressPageNumber >= progressTotalPages() || loading()" class="rounded border px-2 py-1 disabled:opacity-40">Sonraki</button></div></div></div>
        @if (progressDetails(); as details) {
          <div class="dialog-backdrop" (click)="closeProgressDetails()" aria-hidden="true"></div>
          <section class="progress-dialog" role="dialog" aria-modal="true" aria-labelledby="progress-detail-title" cdkTrapFocus cdkTrapFocusAutoCapture>
            <header class="progress-dialog-header">
              <div><p class="muted">{{ selectedProgress()?.programTemplateName || 'Öğrenci program ilerlemesi' }}</p><h3 id="progress-detail-title">{{ selectedProgressLabel() }}</h3></div>
              <button type="button" (click)="closeProgressDetails()" class="rounded-md border px-3 py-1 text-sm" aria-label="İlerleme ayrıntısını kapat">Kapat</button>
            </header>
            <div class="grid grid-cols-2 gap-3 sm:grid-cols-4">
              <div class="metric-card"><span>Program günü</span><strong>{{ programDayLabel({ programDay: (details.progress.currentWeek - 1) * 7 + details.progress.currentDay, totalDays: details.progress.totalDays }) }}</strong></div>
              <div class="metric-card"><span>Güncel hafta</span><strong>{{ details.progress.currentWeek }}</strong></div>
              <div class="metric-card"><span>Zorluk</span><strong>{{ details.progress.currentDifficultyLevel }}</strong></div>
              <div class="metric-card"><span>Başarı</span><strong>%{{ details.progress.averageSuccessRate }}</strong></div>
            </div>
            <p class="muted mt-4">Tamamlanan gün: {{ details.progress.daysCompleted }}, Tamamlanan egzersiz: {{ details.progress.exercisesCompleted }}, Güncel seri: {{ details.progress.currentStreak }}</p>
            <p class="muted mt-4">kelime/dk ve anlama yalnızca bu değerleri üreten ölçümlü egzersizlerde görünür. “Veri yok”, bu etkinlik kaydı için değer oluşmadığını gösterir.</p>
            <section class="data-card mt-4" aria-labelledby="reading-question-analytics-title">
              <div class="flex flex-col justify-between gap-2 sm:flex-row sm:items-center"><div><h4 id="reading-question-analytics-title">Okuma sorusu analizi</h4><p class="muted">Öğrencinin kayıtlı okuma sorusu yanıtları, soru türü ve Bloom düzeyine göre gruplanır.</p></div>@if (details.readingQuestionAnalytics.dataAvailable) {<span class="status-chip">{{ details.readingQuestionAnalytics.totalQuestionsAttempted }} yanıt</span>}</div>
              @if (details.readingQuestionAnalytics.dataAvailable) {
                <div class="mt-3 grid grid-cols-3 gap-3"><div class="metric-card"><span>Toplam cevap</span><strong>{{ details.readingQuestionAnalytics.totalQuestionsAttempted }}</strong></div><div class="metric-card"><span>Doğru cevap</span><strong>{{ details.readingQuestionAnalytics.correctAnswers }}</strong></div><div class="metric-card"><span>Başarı</span><strong>%{{ details.readingQuestionAnalytics.successRate }}</strong></div></div>
                <div class="mt-4 grid grid-cols-1 gap-4 lg:grid-cols-2"><div><h5>Soru türü</h5><div class="overflow-x-auto"><table class="data-table"><thead><tr><th>Tür</th><th>Cevap</th><th>Doğru</th><th>Başarı</th></tr></thead><tbody>@for (item of details.readingQuestionAnalytics.questionTypes; track item.type) {<tr><td>{{ item.type }}</td><td>{{ item.questionsAttempted }}</td><td>{{ item.correctAnswers }}</td><td>%{{ item.successRate }}</td></tr>} @empty {<tr><td colspan="4" class="empty">Soru türü kırılımı yok.</td></tr>}</tbody></table></div></div><div><h5>Bloom düzeyi</h5><div class="overflow-x-auto"><table class="data-table"><thead><tr><th>Düzey</th><th>Cevap</th><th>Doğru</th><th>Başarı</th></tr></thead><tbody>@for (item of details.readingQuestionAnalytics.bloomLevels; track item.level) {<tr><td>{{ item.level }}, {{ item.label }}</td><td>{{ item.questionsAttempted }}</td><td>{{ item.correctAnswers }}</td><td>%{{ item.successRate }}</td></tr>} @empty {<tr><td colspan="4" class="empty">Bloom kırılımı yok.</td></tr>}</tbody></table></div></div></div>
              } @else { <p class="empty mt-3">{{ details.readingQuestionAnalytics.unavailableReason || 'Okuma sorusu yanıtı bulunmuyor.' }}</p> }
            </section>
            <div class="mt-2 overflow-x-auto"><table class="data-table"><thead><tr><th>Tarih</th><th>Egzersiz</th><th>Tür</th><th>Program günü</th><th>Sonuç</th><th>Süre</th><th>Doğru</th><th>Başarı</th><th>Kelime/dk</th><th>Anlama</th><th>Ölçüm</th></tr></thead><tbody>@for (log of details.recentLogs; track log.id) {<tr><td>{{ log.completedDate | date:'dd.MM.yyyy HH:mm' }}</td><td>{{ log.exerciseTitle || 'Egzersiz bilgisi yok' }}</td><td>{{ log.exerciseTypeDisplayName || 'Tür bilgisi yok' }}</td><td>{{ log.programDay || ((log.weekNumber - 1) * 7 + log.dayNumber) }}</td><td>{{ log.isPassed ? 'Geçti' : 'Başarısız' }}</td><td>{{ log.timeSpentSeconds }} sn</td><td>{{ log.correctCount }} / {{ log.totalAttempts }}</td><td>{{ log.successRate === null ? 'Veri yok' : ('%' + log.successRate) }}</td><td>{{ log.averageWpm === null ? 'Veri yok' : (log.averageWpm + ' kelime/dk') }}</td><td>{{ log.averageComprehension === null ? 'Veri yok' : ('%' + log.averageComprehension) }}</td><td>{{ measurementStatusLabel(log.measurementStatus) }}</td></tr>} @empty {<tr><td colspan="11" class="empty">Son kayıt yok.</td></tr>}</tbody></table></div>
          </section>
        }
        </section>
      }

      @if (selectedTab() === 'teacher') {
        <section class="space-y-4" aria-labelledby="teacher-analytics-title">
          <div class="data-card">
            <h2 id="teacher-analytics-title">Öğretmen analitiği</h2>
            <p class="muted">Sınıf, atama, içerik ve zaman/ilerleme özetlerini görmek için yetki kapsamınızdaki öğretmenlerden birini seçin.</p>
            <form (ngSubmit)="loadTeacherAnalytics()" class="teacher-form">
              <mat-form-field appearance="outline" subscriptSizing="dynamic">
                <mat-label>Öğretmen ara ve seç</mat-label>
                <input matInput [(ngModel)]="teacherSearch" (ngModelChange)="searchTeachers($event)" name="teacherSearch"
                  [matAutocomplete]="teacherAutocomplete" autocomplete="off" placeholder="Ad veya e-posta yazın" />
                <mat-autocomplete #teacherAutocomplete="matAutocomplete" [displayWith]="displayTeacher" (optionSelected)="selectTeacher($event)">
                  @for (group of teacherGroups(); track group.institutionName) {
                    <mat-optgroup [label]="group.institutionName">
                      @for (teacher of group.teachers; track teacher.userId) {
                        <mat-option [value]="teacher">
                          <span class="teacher-option-name">{{ teacher.fullName }}</span>
                          <span class="teacher-option-email">{{ teacher.email }}</span>
                        </mat-option>
                      }
                    </mat-optgroup>
                  }
                </mat-autocomplete>
              </mat-form-field>
              <button type="submit" class="rounded-lg bg-(--ui-brand) px-4 py-2 text-sm font-medium text-(--ui-brand-contrast) disabled:opacity-50" [disabled]="loading() || !teacherId">Göster</button>
            </form>
            @if (teachersLoading()) { <p class="muted mt-2" role="status">Öğretmenler yükleniyor…</p> }
            @if (!teachersLoading() && teacherGroups().length === 0) { <p class="muted mt-2">Aramanızla eşleşen aktif öğretmen bulunamadı.</p> }
          </div>
          @if (teacherClassOverview(); as overview) {
            <div class="grid grid-cols-2 gap-3 lg:grid-cols-4"><div class="metric-card"><span>Öğrenci</span><strong>{{ overview.totalStudents }}</strong></div><div class="metric-card"><span>Aktif öğrenci</span><strong>{{ overview.activeStudentsDataAvailable ? overview.activeStudents : 'Veri yok' }}</strong></div><div class="metric-card"><span>Ort. kelime/dk</span><strong>{{ overview.classAverageWpmDataAvailable ? overview.classAverageWpm : 'Veri yok' }}</strong></div><div class="metric-card"><span>Ort. anlama</span><strong>{{ overview.classAverageComprehensionDataAvailable ? (overview.classAverageComprehension + '%') : 'Veri yok' }}</strong></div></div>
            <div class="grid grid-cols-1 gap-4 lg:grid-cols-2"><div class="data-card"><h3>En iyi performans</h3><table class="data-table"><thead><tr><th>Öğrenci</th><th>Kelime/dk</th><th>Anlama</th><th>Aktivite</th></tr></thead><tbody>@for (student of overview.topPerformers; track student.studentIdentifier) {<tr><td>{{ student.studentIdentifier }}</td><td>{{ student.averageWpm }}</td><td>%{{ student.averageComprehension }}</td><td>{{ student.activitiesCompleted }}</td></tr>} @empty {<tr><td colspan="4" class="empty">Veri yok.</td></tr>}</tbody></table></div><div class="data-card"><h3>Destek gerekenler</h3><table class="data-table"><thead><tr><th>Öğrenci</th><th>Kelime/dk</th><th>Anlama</th><th>Düzey</th></tr></thead><tbody>@for (student of overview.studentsNeedingSupport; track student.studentIdentifier) {<tr><td>{{ student.studentIdentifier }}</td><td>{{ student.averageWpm }}</td><td>%{{ student.averageComprehension }}</td><td>{{ student.performanceLevel }}</td></tr>} @empty {<tr><td colspan="4" class="empty">Veri yok.</td></tr>}</tbody></table></div></div>
          }
          @if (teacherAssignmentAnalytics(); as assignments) {<div class="data-card"><h3>Atama analitiği</h3>@if (assignments.completionStats; as completion) {<p class="muted">Tamamlanan: {{ completion.completed }}, Devam eden: {{ completion.inProgress }}, Başlamayan: {{ completion.notStarted }}, Tamamlanma: %{{ completion.completionRate }}</p>} @if (!assignments.dataAvailable) {<p class="empty">{{ assignments.unavailableReason || 'Atama verisi yok.' }}</p>} @else {<div class="overflow-x-auto"><table class="data-table"><thead><tr><th>Öğrenci</th><th>Durum</th><th>Puan</th><th>Teslim</th></tr></thead><tbody>@for (student of assignments.studentBreakdown; track student.studentId) {<tr><td>{{ student.studentName }}</td><td>{{ student.status }}</td><td>{{ student.score ?? '-' }}</td><td>{{ student.submittedAt ? (student.submittedAt | date:'dd.MM.yyyy HH:mm') : '-' }}</td></tr>} @empty {<tr><td colspan="4" class="empty">Veri yok.</td></tr>}</tbody></table></div>}</div>}
          @if (teacherContentAnalysis(); as content) {<div class="data-card"><h3>Öğretmen içerik analizi</h3><div class="overflow-x-auto"><table class="data-table"><thead><tr><th>Egzersiz türü</th><th>Tamamlanma</th><th>Aktif öğrenci</th><th>Ort. puan</th></tr></thead><tbody>@for (item of content.exerciseAnalysis; track item.exerciseTypeName) {<tr><td>{{ item.exerciseTypeName }}</td><td>{{ item.totalCompletions }}</td><td>{{ item.activeStudents }}</td><td>{{ exerciseScoreLabel(item.averageScore) }}</td></tr>} @empty {<tr><td colspan="4" class="empty">Veri yok.</td></tr>}</tbody></table></div></div>}
          @if (teacherTimeProgress(); as progress) {<div class="data-card"><h3>İlerleme eğilimleri</h3><div class="grid grid-cols-1 gap-4 lg:grid-cols-2"><div><h4>İyileşen öğrenciler</h4><ul class="simple-list">@for (student of progress.improvingStudents; track student.studentId) {<li><span>{{ student.studentName }}</span><strong>+{{ student.improvement }}</strong></li>} @empty {<li class="empty">Veri yok.</li>}</ul></div><div><h4>Gerileyen öğrenciler</h4><ul class="simple-list">@for (student of progress.decliningStudents; track student.studentId) {<li><span>{{ student.studentName }}</span><strong>{{ student.improvement }}</strong></li>} @empty {<li class="empty">Veri yok.</li>}</ul></div></div></div>}
        </section>
      }

      @if (loading()) {<div class="text-center text-sm text-(--ui-text-muted)" role="status">Yükleniyor…</div>}
    </main>
  `,
  changeDetection: ChangeDetectionStrategy.Eager,
  styles: [`
    .metric-card, .data-card { border: 1px solid var(--ui-border); border-radius: .75rem; background: var(--ui-surface); padding: 1rem; }
    /* Lively design (21.11.2026): counts in soft tones that cycle, numbers in the tone's strong colour, rising once in order. */
    .metric-card { --tone: var(--ds-success); --tone-soft: var(--ds-success-soft); border: 0; border-radius: 16px; background: var(--tone-soft); animation: metric-rise .5s cubic-bezier(.2,.8,.2,1) both; }
    .metric-card:nth-child(4n + 2) { --tone: var(--ds-info); --tone-soft: var(--ds-info-soft); animation-delay: 50ms; }
    .metric-card:nth-child(4n + 3) { --tone: var(--ds-violet); --tone-soft: var(--ds-violet-soft); animation-delay: 100ms; }
    .metric-card:nth-child(4n + 4) { --tone: var(--ds-warning); --tone-soft: var(--ds-warning-soft); animation-delay: 150ms; }
    .metric-card span { display: block; font-size: .8125rem; font-weight: 600; color: var(--ui-text); }
    .metric-card strong { display: block; margin-top: .4rem; font-size: 1.6rem; font-weight: 700; color: var(--tone); font-variant-numeric: tabular-nums; }
    .chart-pair { display: grid; grid-template-columns: repeat(2, minmax(0, 1fr)); gap: 1.5rem; }
    @media (max-width: 900px) { .chart-pair { grid-template-columns: minmax(0, 1fr); } }
    @keyframes metric-rise { from { opacity: 0; transform: translateY(10px); } }
    @media (prefers-reduced-motion: reduce) { .metric-card { animation: none; } }
    .data-card h3 { margin-bottom: .75rem; font-size: .875rem; font-weight: 600; color: var(--ui-text); }
    .data-card h4, .data-card h5 { margin-bottom: .5rem; font-size: .875rem; font-weight: 600; color: var(--ui-text); }
    .muted { font-size: .875rem; color: var(--ui-text-muted); }
    .status-chip { display: inline-flex; align-items: center; border-radius: 999px; background: var(--ui-surface-muted); padding: .25rem .6rem; font-size: .75rem; font-weight: 600; color: var(--ui-text-muted); white-space: nowrap; }
    .data-table { width: 100%; text-align: left; font-size: .875rem; }
    .data-table th { border-bottom: 1px solid var(--ui-border); padding: .5rem .75rem; font-size: .75rem; color: var(--ui-text-muted); }
    .data-table td { border-bottom: 1px solid var(--ui-border); padding: .5rem .75rem; color: var(--ui-text); }
    .simple-list { display: grid; gap: .5rem; font-size: .875rem; color: var(--ui-text); }
    .simple-list li { display: flex; align-items: center; justify-content: space-between; gap: .75rem; border-bottom: 1px solid var(--ui-border); padding-bottom: .5rem; }
    .empty { padding: 1.5rem 0; text-align: center; font-size: .875rem; color: var(--ui-text-muted); }
    .teacher-form { display: flex; align-items: center; gap: .75rem; margin-top: 1rem; }
    .teacher-form mat-form-field { width: min(100%, 32rem); }
    .teacher-option-name, .teacher-option-email { display: block; line-height: 1.25rem; }
    .teacher-option-email { color: var(--ui-text-muted); font-size: .75rem; }
    .dialog-backdrop { position: fixed; inset: 0; z-index: 999; background: color-mix(in srgb, var(--ui-text) 50%, transparent); }
    .progress-dialog { position: fixed; z-index: 1000; top: 50%; left: 50%; width: min(56rem, calc(100vw - 2rem)); max-height: calc(100vh - 2rem); overflow: auto; transform: translate(-50%, -50%); border: 1px solid var(--ui-border); border-radius: .75rem; background: var(--ui-surface); padding: 1.25rem; box-shadow: 0 25px 50px color-mix(in srgb, var(--ui-text) 25%, transparent); }
    .progress-dialog-header { display: flex; align-items: start; justify-content: space-between; gap: 1rem; margin-bottom: 1rem; }
    .progress-dialog-header h3 { margin: 0; }
    @media (max-width: 640px) { .teacher-form { align-items: stretch; flex-direction: column; } .teacher-form mat-form-field { width: 100%; } }
  `]
})
export class SpeedReadingAnalyticsComponent implements OnInit, OnDestroy {
  /** Türkçe sayı biçimi: ondalık virgül, en çok iki basamak. */
  num(value: number | null | undefined): string { return new Intl.NumberFormat('tr-TR', { maximumFractionDigits: 2 }).format(Number(value) || 0); }
  // Lively design (21.11.2026): chart inputs for the tables below them (the tables stay as the accessible detail).
  readonly chartPoints = analyticsChartPoints;
  levelSpeed(rows: { difficultyLevel: number; averageWpm: number }[]): AdminPoint[] {
    return rows.map(row => ({ label: `Seviye ${row.difficultyLevel}`, value: row.averageWpm }));
  }
  exerciseSuccess(rows: { exerciseTypeName: string; averageScore: number | null }[]): AdminPoint[] {
    return rows.filter(row => row.averageScore !== null).map(row => ({ label: this.reportLabel(row.exerciseTypeName), value: row.averageScore ?? 0 }));
  }
  programParts(rows: { programName: string; studentCount: number }[]): AdminPart[] {
    const tones: AdminTone[] = ['success', 'info', 'violet', 'honey', 'orange'];
    return rows.slice(0, 5).map((row, i) => ({ label: row.programName, value: row.studentCount, tone: tones[i] }));
  }
  weeklyPoints(rows: { weekNumber: number; averageProgress: number }[]): AdminPoint[] {
    return rows.map(row => ({ label: `${row.weekNumber}. hafta`, value: row.averageProgress }));
  }
  institutionActivity(rows: { institutionName: string; totalActivities: number }[]): AdminPoint[] {
    return rows.slice(0, 12).map(row => ({ label: row.institutionName, value: row.totalActivities }));
  }

  private readonly service = inject(SpeedReadingAdminService);
  private readonly authService = inject(AuthService);
  private readonly toaster = inject(ToasterService);
  private readonly identityService = inject(IdentityService);
  private readonly platformId = inject(PLATFORM_ID);
  private readonly route = inject(ActivatedRoute);
  private request?: Subscription;
  private progressDetailsRequest?: Subscription;
  private teacherDirectoryRequest?: Subscription;
  private teacherSearchTimer?: ReturnType<typeof setTimeout>;
  private progressSearchTimer?: ReturnType<typeof setTimeout>;
  private progressDetailsRequestId = 0;
  private progressDetailsOpener?: HTMLElement;

  readonly canPlatformAnalytics = computed(() => this.authService.hasPermission(ADMIN_PERMISSIONS.speedReadingPlatformAnalytics));
  readonly canProgress = computed(() => this.authService.hasPermission(ADMIN_PERMISSIONS.speedReadingProgressView));
  readonly canResetProgress = computed(() => this.authService.hasPermission(ADMIN_PERMISSIONS.speedReadingProgramManage));
  readonly canDeleteStudentData = computed(() =>
    this.authService.userProfile?.()?.roles.includes('SystemAdmin') === true &&
    this.authService.hasPermission(ADMIN_PERMISSIONS.privacyManage));
  readonly canTeacherAnalytics = computed(() => this.authService.hasPermission(ADMIN_PERMISSIONS.speedReadingReportView));
  readonly tabs: ReadonlyArray<{ value: SpeedReadingAnalyticsTab; label: string; visible: () => boolean }> = [
    { value: 'platform', label: 'Platform kullanımı', visible: () => this.canPlatformAnalytics() },
    { value: 'content', label: 'İçerik analizi', visible: () => this.canPlatformAnalytics() },
    { value: 'health', label: 'Öğrenme sağlığı', visible: () => this.canPlatformAnalytics() },
    { value: 'institutions', label: 'Kurumlar', visible: () => this.canPlatformAnalytics() },
    { value: 'programs', label: 'Programlar', visible: () => this.canPlatformAnalytics() },
    { value: 'progress', label: 'Öğrenci ilerlemeleri', visible: () => this.canProgress() },
    { value: 'teacher', label: 'Öğretmen analitiği', visible: () => this.canTeacherAnalytics() }
  ];

  readonly selectedTab = signal<SpeedReadingAnalyticsTab>('platform');
  readonly loading = signal(false);
  readonly error = signal('');
  readonly platformUsage = signal<AdminPlatformUsageAnalytics | null>(null);
  readonly contentAnalysis = signal<AdminContentAnalysisAnalytics | null>(null);
  readonly systemHealth = signal<AdminSystemHealthAnalytics | null>(null);
  readonly institutionAnalytics = signal<AdminInstitutionAnalytics | null>(null);
  readonly programAnalytics = signal<SpeedReadingProgramAnalytics | null>(null);
  readonly progressPage = signal<SpeedReadingPage<AdminStudentProgressSummary> | null>(null);
  readonly progressDetails = signal<AdminStudentProgressDetails | null>(null);
  readonly selectedProgress = signal<AdminStudentProgressSummary | null>(null);
  readonly teacherClassOverview = signal<SpeedReadingTeacherClassOverviewAnalytics | null>(null);
  readonly teacherAssignmentAnalytics = signal<SpeedReadingTeacherAssignmentAnalytics | null>(null);
  readonly teacherContentAnalysis = signal<SpeedReadingTeacherContentAnalysisAnalytics | null>(null);
  readonly teacherTimeProgress = signal<SpeedReadingTeacherTimeProgressAnalytics | null>(null);
  readonly teachers = signal<SpeedReadingTeacherDirectoryItem[]>([]);
  readonly teachersLoading = signal(false);
  readonly teacherGroups = computed<TeacherGroup[]>(() => {
    const groups = new Map<string, { name: string; teachers: SpeedReadingTeacherDirectoryItem[] }>();
    for (const teacher of this.teachers()) {
      const key = teacher.institutionId || 'independent';
      const name = teacher.institutionName?.trim() || 'Kuruma bağlı olmayanlar';
      const group = groups.get(key) ?? { name, teachers: [] };
      group.teachers.push(teacher);
      groups.set(key, group);
    }
    const nameCounts = [...groups.values()].reduce((counts, group) =>
      counts.set(group.name, (counts.get(group.name) ?? 0) + 1), new Map<string, number>());
    return [...groups.entries()]
      .sort(([, left], [, right]) => left.name.localeCompare(right.name, 'tr'))
      .map(([key, group]) => ({
        institutionName: (nameCounts.get(group.name) ?? 0) > 1 && key !== 'independent'
          ? `${group.name}, ${key.slice(0, 8)}`
          : group.name,
        teachers: group.teachers.sort((left, right) => left.fullName.localeCompare(right.fullName, 'tr'))
      }));
  });
  dateFrom = this.defaultDate(-29);
  dateTo = this.defaultDate(0);
  progressSearch = '';
  teacherId = '';
  teacherSearch: string | SpeedReadingTeacherDirectoryItem = '';
  progressPageNumber = 1;
  private readonly progressPageSize = 25;

  dailyPlatformMetrics(data: AdminPlatformUsageAnalytics): DailyPlatformMetricRow[] {
    return combineDailyPlatformMetrics(data);
  }

  progressStudentLabel(progress: AdminStudentProgressSummary): string {
    return progressStudentLabel(progress);
  }

  programDayLabel(value: { programDay?: number | null; totalDays?: number | null }): string {
    return programDayLabel(value);
  }

  exerciseScoreLabel(score: number | null | undefined): string {
    return exerciseScoreLabel(score);
  }

  reportLabel(value: string | null | undefined): string {
    return speedReadingReportLabel(value);
  }

  measurementStatusLabel(status: string): string {
    return measurementStatusLabel(status);
  }

  selectedProgressLabel(): string {
    const progress = this.selectedProgress();
    return progress ? progressStudentLabel(progress) : 'İlerleme ayrıntısı';
  }

  ngOnInit(): void {
    if (!isPlatformBrowser(this.platformId)) return;
    const requestedTab = this.route.snapshot.queryParamMap.get('tab');
    const queryTab = this.tabs.find(tab => tab.value === requestedTab && tab.visible())?.value;
    const initialTab = this.route.snapshot.data['defaultTab'] as SpeedReadingAnalyticsTab | undefined;
    if (queryTab) this.selectedTab.set(queryTab);
    else if (initialTab) this.selectedTab.set(initialTab);
    else if (!this.canPlatformAnalytics() && this.canProgress()) this.selectedTab.set('progress');
    this.load();
  }

  ngOnDestroy(): void {
    this.request?.unsubscribe();
    this.progressDetailsRequest?.unsubscribe();
    this.teacherDirectoryRequest?.unsubscribe();
    if (this.teacherSearchTimer) clearTimeout(this.teacherSearchTimer);
    if (this.progressSearchTimer) clearTimeout(this.progressSearchTimer);
  }

  selectTab(tab: SpeedReadingAnalyticsTab): void {
    if (this.selectedTab() === tab) return;
    this.selectedTab.set(tab);
    this.error.set('');
    if (tab === 'teacher') this.loadTeachers();
    this.load();
  }

  applyFilters(): void {
    if (!this.dateFrom || !this.dateTo || this.dateFrom > this.dateTo) {
      this.error.set('Geçerli bir tarih aralığı seçin.');
      return;
    }
    this.load();
  }

  searchProgress(): void {
    if (this.selectedTab() !== 'progress') return;
    this.progressPageNumber = 1;
    if (this.progressSearchTimer) clearTimeout(this.progressSearchTimer);
    this.progressSearchTimer = setTimeout(() => this.loadProgress(), 250);
  }

  changeProgressPage(page: number): void {
    if (page < 1 || page > this.progressTotalPages()) return;
    this.progressPageNumber = page;
    this.loadProgress();
  }

  progressTotalPages(): number {
    return Math.max(1, Math.ceil((this.progressPage()?.totalCount ?? 0) / this.progressPageSize));
  }

  openProgress(item: AdminStudentProgressSummary): void {
    this.progressDetailsRequest?.unsubscribe();
    const requestId = ++this.progressDetailsRequestId;
    this.progressDetailsOpener = isPlatformBrowser(this.platformId)
      && document.activeElement instanceof HTMLElement
      ? document.activeElement
      : undefined;
    this.loading.set(true);
    this.error.set('');
    this.selectedProgress.set(item);
    this.progressDetails.set(null);
    this.progressDetailsRequest = this.service.getStudentProgressDetails(item.id).pipe(
      finalize(() => {
        if (requestId === this.progressDetailsRequestId) this.loading.set(false);
      })
    ).subscribe({
      next: details => {
        if (requestId === this.progressDetailsRequestId) this.progressDetails.set(details);
      },
      error: () => this.error.set('Öğrenci ilerleme ayrıntısı yüklenemedi. Sayfayı yenileyip yeniden deneyin.')
    });
  }

  async resetProgress(item: AdminStudentProgressSummary): Promise<void> {
    if (!this.canResetProgress() || !await this.toaster.confirm('Bu öğrencinin program ilerlemesi sıfırlansın mı?', { title: 'İlerlemeyi sıfırla' })) return;

    this.loading.set(true);
    this.error.set('');
    this.service.resetStudentProgress(item.id).subscribe({
      next: () => {
        this.selectedProgress.set(null);
        this.progressDetails.set(null);
        this.loadProgress();
      },
      error: () => {
        this.loading.set(false);
        this.error.set('Öğrenci ilerlemesi sıfırlanamadı.');
      }
    });
  }

  private load(): void {
    if (this.selectedTab() === 'progress') {
      this.loadProgress();
      return;
    }

    if (this.selectedTab() === 'teacher') {
      if (!this.canTeacherAnalytics()) {
        this.error.set('Bu analitik ekranı için ReportView yetkisi gerekir.');
        return;
      }
      if (!this.teacherId.trim()) {
        if (!this.teachersLoading() && this.teachers().length === 0) this.loadTeachers();
        return;
      }
      this.loadTeacherAnalytics();
      return;
    }

    if (!this.canPlatformAnalytics()) {
      this.error.set('Bu analitik ekranı için PlatformAnalyticsView yetkisi gerekir.');
      return;
    }

    this.request?.unsubscribe();
    this.loading.set(true);
    this.error.set('');
    const range = [this.dateFrom, this.dateTo] as const;
    switch (this.selectedTab()) {
      case 'platform':
        this.loadAnalyticsRequest(this.service.getPlatformUsage(...range), value => this.platformUsage.set(value));
        break;
      case 'content':
        this.loadAnalyticsRequest(this.service.getContentAnalysis(...range), value => this.contentAnalysis.set(value));
        break;
      case 'health':
        this.loadAnalyticsRequest(this.service.getSystemHealth(...range), value => this.systemHealth.set(value));
        break;
      case 'institutions':
        this.loadAnalyticsRequest(this.service.getInstitutionAnalytics(...range), value => this.institutionAnalytics.set(value));
        break;
      case 'programs':
        this.loadAnalyticsRequest(this.service.getProgramAnalytics(), value => this.programAnalytics.set(value));
        break;
    }
  }

  loadTeacherAnalytics(): void {
    if (!this.teacherId.trim()) {
      this.error.set('Analitiği görüntülemek için bir öğretmen seçin.');
      return;
    }

    this.request?.unsubscribe();
    this.loading.set(true);
    this.error.set('');
    const range = [this.dateFrom, this.dateTo] as const;
    this.request = forkJoin({
      overview: this.service.getTeacherClassOverview(this.teacherId.trim(), ...range),
      assignments: this.service.getTeacherAssignmentAnalytics(this.teacherId.trim(), ...range),
      content: this.service.getTeacherContentAnalysis(this.teacherId.trim(), ...range),
      time: this.service.getTeacherTimeProgress(this.teacherId.trim(), ...range)
    }).pipe(finalize(() => this.loading.set(false))).subscribe({
      next: result => { this.teacherClassOverview.set(result.overview); this.teacherAssignmentAnalytics.set(result.assignments); this.teacherContentAnalysis.set(result.content); this.teacherTimeProgress.set(result.time); },
      error: () => this.error.set('Öğretmen analitik verisi yüklenemedi; öğretmenin yetki kapsamınızda olduğunu kontrol edin.')
    });
  }

  async deleteStudentData(item: AdminStudentProgressSummary): Promise<void> {
    if (!this.canDeleteStudentData() || !await this.toaster.confirm(
      `${progressStudentLabel(item)} öğrencisinin tüm hızlı okuma profili, egzersizleri ve sonuçları kalıcı olarak silinsin mi? Kimlik hesabı silinmeyecek.`,
      { title: 'Hızlı okuma verilerini kalıcı sil' })) return;

    this.loading.set(true);
    this.error.set('');
    this.service.deleteStudentSpeedReadingData(item.id).subscribe({
      next: result => {
        this.selectedProgress.set(null);
        this.progressDetails.set(null);
        this.toaster.success(`${result.deletedRecordCount} hızlı okuma kaydı silindi.`);
        this.loadProgress();
      },
      error: () => {
        this.loading.set(false);
        this.error.set('Hızlı okuma verileri silinemedi. Hukuki saklama engeli veya sunucu hatasını kontrol edin.');
      }
    });
  }

  closeProgressDetails(): void {
    this.progressDetailsRequest?.unsubscribe();
    ++this.progressDetailsRequestId;
    this.loading.set(false);
    this.selectedProgress.set(null);
    this.progressDetails.set(null);
    const opener = this.progressDetailsOpener;
    this.progressDetailsOpener = undefined;
    if (opener && isPlatformBrowser(this.platformId)) setTimeout(() => opener.focus());
  }

  @HostListener('document:keydown.escape')
  closeProgressDetailsOnEscape(): void {
    if (this.progressDetails()) this.closeProgressDetails();
  }

  readonly displayTeacher = (teacher: SpeedReadingTeacherDirectoryItem | string | null): string =>
    typeof teacher === 'string' || !teacher ? teacher ?? '' : `${teacher.fullName}, ${teacher.email}`;

  searchTeachers(value: string | SpeedReadingTeacherDirectoryItem): void {
    if (typeof value !== 'string') return;
    this.teacherId = '';
    this.clearTeacherAnalytics();
    if (this.teacherSearchTimer) clearTimeout(this.teacherSearchTimer);
    this.teacherSearchTimer = setTimeout(() => this.loadTeachers(value), 250);
  }

  selectTeacher(event: MatAutocompleteSelectedEvent): void {
    const teacher = event.option.value as SpeedReadingTeacherDirectoryItem;
    this.clearTeacherAnalytics();
    this.teacherId = teacher.userId;
    this.teacherSearch = teacher;
    this.error.set('');
  }

  private loadTeachers(search = ''): void {
    this.teacherDirectoryRequest?.unsubscribe();
    this.teachersLoading.set(true);
    const normalizedSearch = search.trim();
    this.teacherDirectoryRequest = this.identityService.getSpeedReadingTeachers(1, 100, normalizedSearch)
      .pipe(
        switchMap(firstPage => {
          const pageCount = Math.ceil(firstPage.totalCount / firstPage.pageSize);
          if (pageCount <= 1) return [firstPage.items ?? []];
          const remainingPages = Array.from({ length: pageCount - 1 }, (_, index) =>
            this.identityService.getSpeedReadingTeachers(index + 2, 100, normalizedSearch));
          return forkJoin(remainingPages).pipe(
            map(pages => [firstPage.items ?? [], ...pages.map(page => page.items ?? [])].flat()));
        }),
        finalize(() => this.teachersLoading.set(false))
      )
      .subscribe({
        next: teachers => this.teachers.set(teachers),
        error: () => {
          this.teachers.set([]);
          this.error.set('Öğretmen listesi yüklenemedi. Sayfayı yenileyip yeniden deneyin.');
        }
      });
  }

  private clearTeacherAnalytics(): void {
    this.request?.unsubscribe();
    this.request = undefined;
    this.loading.set(false);
    this.teacherClassOverview.set(null);
    this.teacherAssignmentAnalytics.set(null);
    this.teacherContentAnalysis.set(null);
    this.teacherTimeProgress.set(null);
  }

  private loadAnalyticsRequest<T>(request: Observable<T>, apply: (value: T) => void): void {
    this.request = request.pipe(finalize(() => this.loading.set(false))).subscribe({
      next: apply,
      error: () => this.error.set('Hızlı Okuma analitik verisi yüklenemedi. Sayfayı yenileyip yeniden deneyin.')
    });
  }

  private loadProgress(): void {
    if (!this.canProgress()) {
      this.error.set('Bu ekran için ProgressView yetkisi gerekir.');
      return;
    }

    this.request?.unsubscribe();
    this.loading.set(true);
    this.error.set('');
    this.request = this.service.getStudentProgress(this.progressPageNumber, this.progressPageSize, this.progressSearch)
      .pipe(finalize(() => this.loading.set(false))).subscribe({
        next: page => this.progressPage.set(page),
        error: () => this.error.set('Öğrenci ilerlemeleri yüklenemedi. Sayfayı yenileyip yeniden deneyin.')
      });
  }

  private defaultDate(offsetDays: number): string {
    const date = new Date();
    date.setDate(date.getDate() + offsetDays);
    return localIsoDate(date);
  }
}
