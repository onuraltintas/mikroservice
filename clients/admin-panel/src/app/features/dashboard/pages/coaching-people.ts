import { CommonModule, isPlatformBrowser } from '@angular/common';
import { EDUCATION_STAGES, EducationStage, educationLabel, educationRequest, gradesFor, isStudentStage, stageOf } from '../../coaching-portal/coaching-education';
import { Component, inject, OnInit, PLATFORM_ID, signal, ChangeDetectionStrategy } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { CoachingAdminStudyComponent } from './coaching-admin-study';
import { CoachingFinanceComponent } from '../../coaching-portal/pages/coaching-finance.component';
import { ActivatedRoute, Router } from '@angular/router';
import { forkJoin, Observable } from 'rxjs';
import { AuthService } from '../../../core/auth/auth.service';
import {
  CoachingAdminReadScope, CoachingAdminService, CoachingAdminStudentDetail, CoachingAdminStudentHistoryPage,
  CoachingStudentHistoryType, CoachingStudentRosterItem,
  CoachingStudentRosterPage, CoachingTeacherRosterItem, CoachingTeacherRosterPage,
  TeacherCoachingAnalytics
} from '../../../core/services/coaching-admin.service';
import { CoachingInstitutionMembershipService } from '../../../core/services/coaching-institution-membership.service';
import { InstitutionDto, InstitutionService } from '../../../core/services/institution.service';
import { ToasterService } from '../../../core/services/toaster.service';
import { collectCoachingHistory, coachingHistoryCsv, downloadCoachingHistoryCsv, renderCoachingHistoryPrint } from '../../coaching-portal/coaching-history-export';

import { CoachingLabelPipe } from '../../coaching-portal/coaching-labels';
@Component({
  selector: 'app-coaching-people',
  standalone: true,
  imports: [CoachingLabelPipe, CommonModule, FormsModule, CoachingAdminStudyComponent, CoachingFinanceComponent],
  changeDetection: ChangeDetectionStrategy.Eager,
  template: `
    <section class="space-y-5">
      <div>
        <h1 class="text-2xl font-bold">Koçluk {{ kind === 'students' ? 'Öğrencileri' : 'Öğretmenleri' }}</h1>
        <p class="text-sm text-(--ui-text-muted)">İsim ve hesap bilgileri Identity, sonuçlar yalnızca Koçluk servisinden gelir.</p>
      </div>
      @if (scope()?.isGlobal) {
      <div class="rounded-xl border bg-(--ui-surface) p-4">
        <label class="block text-sm">Kurum ara
          <span class="mt-1 flex gap-2"><input [(ngModel)]="institutionSearch" (keyup.enter)="loadInstitutions()" maxlength="100" class="w-full rounded border px-3 py-2" placeholder="Kurum adı" /><button type="button" class="rounded border px-3" (click)="loadInstitutions()">Ara</button></span>
        </label>
        <label class="mt-3 block text-sm">Kurum
          <select [(ngModel)]="institutionId" (ngModelChange)="onInstitutionChange()" class="mt-1 w-full rounded border px-3 py-2">
            <option value="">Kurum seçin</option>
            @for (institution of institutions(); track institution.id) { <option [value]="institution.id">{{ institution.name }}</option> }
          </select>
        </label>
      </div>
      } @else if (scope()) { <p class="text-sm text-(--ui-text-muted)">Yalnızca kurumunuzun koçluk verileri gösterilir.</p> }

      @if (institutionId) {
        @if (detailId) {
          <button type="button" class="rounded border px-3 py-2 text-sm" (click)="backToList()">← Listeye dön</button>
          @if (loading()) { <p role="status">Ayrıntılar yükleniyor…</p> }
          @if (error()) { <p role="alert" class="text-(--ui-danger)">{{ error() }} <button type="button" class="ml-2 underline" [disabled]="loading()" (click)="retryCurrent()">Yeniden dene</button></p> }
          @if (kind === 'students' && selectedStudent(); as student) {
            <article class="space-y-4 rounded-xl border bg-(--ui-surface) p-5">
              <div><h2 class="text-lg font-semibold">{{ student.firstName }} {{ student.lastName }}</h2><p class="text-sm text-(--ui-text-muted)">{{ student.email }}, {{ educationLabel(student.educationStatus, student.gradeLevel, 'Sınıf yok') }}, {{ student.teacherName || 'Öğretmen atanmamış' }}</p></div>
              @if (canManageMemberships()) {
                <section class="space-y-3 rounded-lg bg-(--ui-surface-muted) p-4 text-sm" aria-labelledby="student-membership-heading">
                  <h3 id="student-membership-heading" class="font-semibold">Kurum üyeliğini yönet</h3>
                  <label class="block">Eğitim durumu
                    <select [ngModel]="editingStage" (ngModelChange)="changeEditingStage($event)" name="editingStage" [disabled]="savingMembership()" class="mt-1 w-full rounded border px-3 py-2">
                      <option value="">Eğitim durumunu seçin</option>
                      @for (item of educationStages; track item.value) { <option [value]="item.value">{{ item.staffLabel }}</option> }
                    </select>
                  </label>
                  @if (isStudentStage(editingStage)) {
                    <label class="block">Sınıf seviyesi
                      <select [(ngModel)]="editingGradeLevel" name="editingGradeLevel" [disabled]="savingMembership()" class="mt-1 w-full rounded border px-3 py-2">
                        <option [ngValue]="null">Sınıf seçin</option>
                        @for (grade of gradesFor(editingStage); track grade) { <option [ngValue]="grade">{{ grade }}. sınıf</option> }
                      </select>
                    </label>
                  }
                  @if (editingClearsSchoolNotice(); as notice) { <p class="text-(--ui-warning)" role="status" data-testid="membership-clears-school">{{ notice }}</p> }
                  <label class="block">Öğretmen ara
                    <span class="mt-1 flex gap-2"><input [(ngModel)]="teacherLookupSearch" maxlength="100" [disabled]="savingMembership()" class="w-full rounded border px-3 py-2" placeholder="Ad veya e-posta" /><button type="button" class="rounded border px-3" [disabled]="teacherLookupLoading() || savingMembership()" (click)="searchInstitutionTeachers()">{{ teacherLookupLoading() ? 'Aranıyor…' : 'Ara' }}</button></span>
                  </label>
                  @if (teacherLookupError()) { <p role="alert" class="text-(--ui-danger)">{{ teacherLookupError() }}</p> }
                  @if (teacherLookupPage() * 25 < teacherLookupTotalCount()) { <button type="button" class="text-sm text-(--ui-brand-text) underline disabled:opacity-50" [disabled]="teacherLookupLoading()" (click)="nextTeacherLookupPage()">Sonraki öğretmenler</button> }
                  <label class="block">Atanan öğretmen
                    <select [(ngModel)]="editingTeacherUserId" name="editingTeacherUserId" [disabled]="savingMembership()" class="mt-1 w-full rounded border px-3 py-2">
                      <option value="">Öğretmen atama</option>
                      @if (student.teacherUserId && !hasTeacherLookupResult(student.teacherUserId)) { <option [value]="student.teacherUserId">{{ student.teacherName || 'Mevcut öğretmen' }}</option> }
                      @for (teacher of teacherLookupResults(); track teacher.userId) { <option [value]="teacher.userId">{{ teacher.firstName }} {{ teacher.lastName }}, {{ teacher.email }}</option> }
                    </select>
                  </label>
                  <button type="button" class="rounded bg-(--ui-brand) px-4 py-2 text-(--ui-brand-contrast) disabled:opacity-50" [disabled]="savingMembership() || !editingStage || isStudentStage(editingStage) && editingGradeLevel === null" (click)="saveStudentMembership()">{{ savingMembership() ? 'Kaydediliyor…' : 'Eğitim durumunu ve atamayı kaydet' }}</button>
                  <p class="text-xs text-(--ui-text-muted)">Bu işlem üyeliği ve öğretmen atamasını günceller; hesabı veya koçluk geçmişini silmez.</p>
                </section>
              }
              @if (studentDetail(); as detail) {
                <div class="grid gap-3 sm:grid-cols-4 text-sm"><p>Ödev: {{ detail.submittedAssignments }}/{{ detail.totalAssignments }} teslim</p><p>Sınav sonucu: {{ detail.totalExams }}</p><p>Seans: {{ detail.totalSessions }}</p><p>Hedef: {{ detail.totalGoals }}</p></div>
                <div class="grid gap-4 lg:grid-cols-2 text-sm">
                  <div><h3 class="font-semibold">Son ödevler</h3>@for (item of detail.assignments; track item.id) { <p class="mt-2">{{ item.title }}, {{ item.status | coachingLabel }}, {{ item.score ?? 'Not yok' }}</p> } @empty { <p class="mt-2 text-(--ui-text-muted)">Ödev yok.</p> }</div>
                  <div><h3 class="font-semibold">Son sınav sonuçları</h3>@for (item of detail.exams; track item.id) { <p class="mt-2">{{ item.title }}, {{ item.score ?? 'puan yok' }}/{{ item.maxScore }}</p> } @empty { <p class="mt-2 text-(--ui-text-muted)">Sonuç yok.</p> }</div>
                </div>
                <p class="text-xs text-(--ui-text-muted)">Bu öğrenciye erişim aktif kurum üyeliğiyle doğrulanır; ayrıntı kurum değişikliği dâhil tüm koçluk geçmişini kapsar.</p>
              }
              @if (scope()?.isGlobal) {
                <app-coaching-admin-study [studentId]="student.userId" />
                <button type="button" class="rounded border px-3 py-2 text-sm" (click)="financeVisible.set(!financeVisible())" [attr.aria-expanded]="financeVisible()">Ücret ve tahsilat</button>
                @if (financeVisible()) { <app-coaching-finance mode="admin" [studentId]="student.userId" /> }
              }
            </article>
            <section class="space-y-3 rounded-xl border bg-(--ui-surface) p-5" aria-labelledby="student-history-heading">
              <div class="flex flex-wrap items-end justify-between gap-3">
                <div><h3 id="student-history-heading" class="font-semibold">Tüm koçluk geçmişi</h3><p class="text-xs text-(--ui-text-muted)">Kurum değişikliği öncesi kayıtlar da dâhil, sayfalı geçmiş.</p></div>
                <button type="button" (click)="exportStudentHistory()" [disabled]="studentHistoryExporting() || studentHistoryLoading()" class="rounded border px-3 py-2 text-sm disabled:opacity-50">{{ studentHistoryExporting() ? 'Tam rapor hazırlanıyor…' : 'Filtreli tam raporu Excel olarak indir' }}</button>
                <button type="button" (click)="printStudentHistory()" [disabled]="studentHistoryExporting() || studentHistoryLoading()" class="rounded border px-3 py-2 text-sm disabled:opacity-50">Filtreli tam raporu yazdır</button>
                <label class="text-sm">Kayıt türü
                  <select [ngModel]="studentHistoryType" (ngModelChange)="selectStudentHistoryType($event)" class="mt-1 rounded border px-3 py-2">
                    @for (option of historyTypeOptions; track option.value) { <option [ngValue]="option.value">{{ option.label }}</option> }
                  </select>
                </label>
              </div>
              <div class="grid gap-3 sm:grid-cols-2 lg:grid-cols-5">
                <label class="text-sm">Başlangıç<input type="date" [(ngModel)]="studentHistoryFromDate" class="mt-1 block w-full rounded border px-2 py-2"></label>
                <label class="text-sm">Bitiş<input type="date" [(ngModel)]="studentHistoryToDate" class="mt-1 block w-full rounded border px-2 py-2"></label>
                <label class="text-sm">Durum<select [(ngModel)]="studentHistoryStatus" class="mt-1 block w-full rounded border px-2 py-2"><option value="">Tümü</option>@for (option of historyStatusOptions[studentHistoryType]; track option.value) { <option [value]="option.value">{{ option.label }}</option> }</select></label>
                <label class="text-sm">Başlık ara<input type="search" [(ngModel)]="studentHistorySearch" maxlength="100" (keyup.enter)="applyStudentHistoryFilters()" class="mt-1 block w-full rounded border px-2 py-2"></label>
                <button type="button" (click)="applyStudentHistoryFilters()" [disabled]="studentHistoryLoading()" class="self-end rounded bg-(--ui-brand) px-3 py-2 text-sm text-(--ui-brand-contrast) disabled:opacity-50">Filtrele</button>
              </div>
              @if (studentHistoryLoading()) { <p role="status">Geçmiş yükleniyor…</p> }
              @if (studentHistory(); as history) {
                <div class="divide-y text-sm">
                  @for (item of history.items; track item.id) {
                    <article class="py-3"><div class="flex flex-wrap justify-between gap-2"><strong>{{ item.title }}</strong><time>{{ item.eventDate | date:'dd.MM.yyyy HH:mm' }}</time></div>
                      <p class="mt-1 text-(--ui-text-muted)">{{ item.status | coachingLabel }}</p>
                      @if (item.category) { <p class="text-(--ui-text-muted)">Kategori: {{ item.category | coachingLabel }}</p> }
                      @if (item.progress !== null && item.progress !== undefined) { <p class="text-(--ui-text-muted)">İlerleme: %{{ item.progress }}</p> }
                      @if (item.score !== null && item.score !== undefined) { <p class="text-(--ui-text-muted)">Puan: {{ item.score }} / {{ item.maxScore ?? '—' }}</p> }
                    </article>
                  } @empty { <p class="py-3 text-(--ui-text-muted)">Bu türde geçmiş kayıt yok.</p> }
                </div>
                <div class="flex items-center gap-3 text-sm"><span>{{ history.totalCount }} kayıt, {{ studentHistoryPage }}. sayfa</span><button type="button" class="rounded border px-2 py-1" [disabled]="studentHistoryPage <= 1 || studentHistoryLoading()" (click)="loadStudentHistory(studentHistoryPage - 1)">Önceki</button><button type="button" class="rounded border px-2 py-1" [disabled]="studentHistoryPage * 25 >= history.totalCount || studentHistoryLoading()" (click)="loadStudentHistory(studentHistoryPage + 1)">Sonraki</button></div>
              }
            </section>
          }
          @if (kind === 'teachers' && selectedTeacher(); as teacher) {
            <article class="space-y-4 rounded-xl border bg-(--ui-surface) p-5">
              <div><h2 class="text-lg font-semibold">{{ teacher.firstName }} {{ teacher.lastName }}</h2><p class="text-sm text-(--ui-text-muted)">{{ teacher.email }}</p></div>
              @if (canManageMemberships()) { <button type="button" class="rounded border border-(--ui-danger) px-3 py-2 text-sm text-(--ui-danger) disabled:opacity-50" [disabled]="savingMembership()" (click)="removeTeacherFromInstitution(teacher)">Öğretmeni kurumdan çıkar</button> }
              @if (teacherAnalytics(); as analytics) {
                <div class="grid gap-3 sm:grid-cols-3 text-sm"><p>Ödev, son 30 gün: {{ analytics.currentPeriod.assignments }}, önceki dönem: {{ analytics.previousPeriod.assignments }}</p><p>Sınav: {{ analytics.currentPeriod.exams }}, önceki: {{ analytics.previousPeriod.exams }}</p><p>Seans: {{ analytics.currentPeriod.sessions }}, önceki: {{ analytics.previousPeriod.sessions }}</p></div>
                <div class="text-sm"><h3 class="font-semibold">Sınav sonuç dağılımı (son 30 gün)</h3><p>Düşük (&lt;%50): {{ analytics.lowResults }}, Orta (%50–79): {{ analytics.mediumResults }}, Yüksek (≥%80): {{ analytics.highResults }}</p></div>
              }
              <div class="text-sm"><h3 class="font-semibold">Atanmış öğrenciler</h3>
                <label class="mt-2 block">Öğrenci ara
                  <span class="mt-1 flex gap-2"><input [(ngModel)]="teacherStudentSearch" (keyup.enter)="loadTeacherStudents(1)" maxlength="100" class="w-full rounded border px-3 py-2" placeholder="Ad veya e-posta" /><button type="button" class="rounded border px-3" (click)="loadTeacherStudents(1)">Ara</button></span>
                </label>
                @for (student of teacherStudents()?.students; track student.userId) { <p class="mt-2">{{ student.firstName }} {{ student.lastName }}, {{ student.email }}</p> } @empty { <p class="mt-2 text-(--ui-text-muted)">Atanmış öğrenci yok.</p> }
                <div class="mt-3 flex items-center gap-3"><span>Toplam {{ teacherStudents()?.totalCount ?? 0 }}</span><button type="button" class="rounded border px-2 py-1" [disabled]="teacherStudentPage <= 1" (click)="loadTeacherStudents(teacherStudentPage - 1)">Önceki</button><button type="button" class="rounded border px-2 py-1" [disabled]="teacherStudentPage * 25 >= (teacherStudents()?.totalCount ?? 0)" (click)="loadTeacherStudents(teacherStudentPage + 1)">Sonraki</button></div>
              </div>
            </article>
          }
        } @else {
          @if (canManageMemberships() && kind === 'teachers') {
            <form class="flex flex-wrap items-end gap-3 rounded-xl border bg-(--ui-surface) p-4" (ngSubmit)="sendTeacherInvitation()">
              <label class="min-w-64 flex-1 text-sm">Öğretmen e-posta adresi
                <input type="email" name="teacherInviteEmail" [(ngModel)]="teacherInviteEmail" required maxlength="254" [disabled]="savingMembership()" class="mt-1 w-full rounded border px-3 py-2" placeholder="ogretmen@ornek.com" />
              </label>
              <button type="submit" [disabled]="savingMembership()" class="rounded bg-(--ui-brand) px-4 py-2 text-(--ui-brand-contrast) disabled:opacity-50">Öğretmen davet et</button>
              <p class="basis-full text-xs text-(--ui-text-muted)">Davet e-postasına katılım bağlantısı gönderilir; öğretmen kabul edince kurum listesine eklenir.</p>
            </form>
          }
          @if (canManageMemberships() && kind === 'students') {
            <section class="space-y-3 rounded-xl border bg-(--ui-surface) p-4">
              <h2 class="font-semibold">Öğrenci davet et</h2>
              <form class="flex flex-wrap items-end gap-3" (ngSubmit)="sendStudentInvitation()">
                <label class="min-w-64 flex-1 text-sm">Öğrenci e-posta adresi
                  <input type="email" name="studentInviteEmail" [(ngModel)]="studentInviteEmail" required maxlength="254" [disabled]="savingMembership()" class="mt-1 w-full rounded border px-3 py-2" placeholder="ogrenci@ornek.com" />
                </label>
                <label class="min-w-64 flex-1 text-sm">Davet sırasında öğretmen ata (isteğe bağlı)
                  <select [(ngModel)]="studentInviteTeacherUserId" name="studentInviteTeacherUserId" [disabled]="savingMembership()" class="mt-1 w-full rounded border px-3 py-2">
                    <option value="">Şimdilik atama yapma</option>
                    @for (teacher of teacherLookupResults(); track teacher.userId) { <option [value]="teacher.userId">{{ teacher.firstName }} {{ teacher.lastName }}, {{ teacher.email }}</option> }
                  </select>
                </label>
                <button type="submit" [disabled]="savingMembership()" class="rounded bg-(--ui-brand) px-4 py-2 text-(--ui-brand-contrast) disabled:opacity-50">Öğrenci davet et</button>
              </form>
              <label class="block text-sm">Atanabilecek öğretmen ara
                <span class="mt-1 flex gap-2"><input [(ngModel)]="teacherLookupSearch" maxlength="100" class="w-full rounded border px-3 py-2" placeholder="Ad veya e-posta" /><button type="button" class="rounded border px-3" [disabled]="teacherLookupLoading()" (click)="searchInstitutionTeachers()">{{ teacherLookupLoading() ? 'Aranıyor…' : 'Ara' }}</button></span>
              </label>
              @if (teacherLookupError()) { <p role="alert" class="text-sm text-(--ui-danger)">{{ teacherLookupError() }}</p> }
              @if (teacherLookupPage() * 25 < teacherLookupTotalCount()) { <button type="button" class="text-sm text-(--ui-brand-text) underline disabled:opacity-50" [disabled]="teacherLookupLoading()" (click)="nextTeacherLookupPage()">Sonraki öğretmenler</button> }
              <p class="text-xs text-(--ui-text-muted)">Öğrenci daveti kabul edildikten sonra kurum listesinde görünür. Davet mevcut hesabı silmez veya değiştirmez.</p>
            </section>
          }
          <div class="rounded-xl border bg-(--ui-surface) p-4">
            <label class="block text-sm">{{ kind === 'students' ? 'Öğrenci' : 'Öğretmen' }} ara
              <span class="mt-1 flex gap-2"><input [(ngModel)]="search" (keyup.enter)="loadPage()" maxlength="100" class="w-full rounded border px-3 py-2" placeholder="Ad veya e-posta" /><button type="button" class="rounded border px-3" (click)="loadPage()">Ara</button></span>
            </label>
            @if (kind === 'students') {
              <label class="mt-3 block text-sm">Sınıf seviyesi
                <select [(ngModel)]="gradeLevelFilter" (ngModelChange)="loadPage()" class="mt-1 w-full rounded border px-3 py-2">
                  <option [ngValue]="null">Tüm sınıflar</option>
                  @for (grade of gradeLevels; track grade) { <option [ngValue]="grade">{{ grade }}. sınıf</option> }
                </select>
              </label>
              <label class="mt-3 block text-sm">Öğretmen ara ve filtrele
                <span class="mt-1 flex gap-2"><input [(ngModel)]="teacherLookupSearch" (keyup.enter)="searchInstitutionTeachers()" maxlength="100" class="w-full rounded border px-3 py-2" placeholder="Ad veya e-posta" /><button type="button" class="rounded border px-3" [disabled]="teacherLookupLoading()" (click)="searchInstitutionTeachers()">{{ teacherLookupLoading() ? 'Aranıyor…' : 'Öğretmenleri bul' }}</button></span>
              </label>
              <label class="mt-3 block text-sm">Atanmış öğretmen
                <select [(ngModel)]="teacherFilterUserId" (ngModelChange)="loadPage()" class="mt-1 w-full rounded border px-3 py-2">
                  <option value="">Tüm öğretmenler</option>
                  @for (teacher of teacherLookupResults(); track teacher.userId) { <option [value]="teacher.userId">{{ teacher.firstName }} {{ teacher.lastName }}, {{ teacher.email }}</option> }
                </select>
              </label>
              @if (teacherLookupError()) { <p role="alert" class="mt-2 text-sm text-(--ui-danger)">{{ teacherLookupError() }}</p> }
              @if (teacherLookupPage() * 25 < teacherLookupTotalCount()) { <button type="button" class="mt-2 text-sm text-(--ui-brand-text) underline disabled:opacity-50" [disabled]="teacherLookupLoading()" (click)="nextTeacherLookupPage()">Sonraki öğretmenler</button> }
            }
            @if (loading()) { <p role="status" class="mt-3">Yükleniyor…</p> }
            @if (error()) { <p role="alert" class="mt-3 text-(--ui-danger)">{{ error() }} <button type="button" class="ml-2 underline" [disabled]="loading()" (click)="retryCurrent()">Yeniden dene</button></p> }
            <div class="mt-4 overflow-x-auto"><table class="min-w-full text-left text-sm"><thead><tr><th class="py-2">Ad</th><th>E-posta</th><th>{{ kind === 'students' ? 'Öğretmen' : 'Kurum' }}</th><th></th></tr></thead><tbody>
              @if (kind === 'students') {
                @for (student of studentPage()?.students; track student.userId) { <tr class="border-t"><td class="py-2">{{ student.firstName }} {{ student.lastName }}</td><td>{{ student.email }}</td><td>{{ student.teacherName || 'Atanmamış' }}</td><td class="space-x-3"><button type="button" class="text-(--ui-brand-text) underline" (click)="openDetail(student.userId)">Ayrıntı</button>@if (canManageMemberships()) { <button type="button" class="text-(--ui-danger) underline disabled:opacity-50" [disabled]="savingMembership()" (click)="removeStudentFromInstitution(student)">Kurumdan çıkar</button> }</td></tr> }
              } @else {
                @for (teacher of teacherPage()?.teachers; track teacher.userId) { <tr class="border-t"><td class="py-2">{{ teacher.firstName }} {{ teacher.lastName }}</td><td>{{ teacher.email }}</td><td>{{ selectedInstitutionName() }}</td><td class="space-x-3"><button type="button" class="text-(--ui-brand-text) underline" (click)="openDetail(teacher.userId)">Ayrıntı</button>@if (canManageMemberships()) { <button type="button" class="text-(--ui-danger) underline disabled:opacity-50" [disabled]="savingMembership()" (click)="removeTeacherFromInstitution(teacher)">Kurumdan çıkar</button> }</td></tr> }
              }
            </tbody></table></div>
            <div class="mt-3 flex items-center gap-3 text-sm"><span>Toplam {{ totalCount() }}, {{ pageNumber }}. sayfa</span><button type="button" class="rounded border px-2 py-1" [disabled]="pageNumber <= 1 || loading()" (click)="loadPage(pageNumber - 1)">Önceki</button><button type="button" class="rounded border px-2 py-1" [disabled]="pageNumber * 25 >= totalCount() || loading()" (click)="loadPage(pageNumber + 1)">Sonraki</button></div>
          </div>
        }
      } @else { <p class="text-sm text-(--ui-text-muted)">Liste için kurum seçin.</p> }
    </section>
  `
})
export class CoachingPeopleComponent implements OnInit {
  readonly financeVisible = signal(false);
  private readonly service = inject(CoachingAdminService);
  private readonly membershipService = inject(CoachingInstitutionMembershipService);
  private readonly institutionService = inject(InstitutionService);
  private readonly authService = inject(AuthService);
  private readonly toaster = inject(ToasterService);
  private readonly route = inject(ActivatedRoute);
  private readonly router = inject(Router);
  private readonly platformId = inject(PLATFORM_ID);
  readonly kind = this.route.snapshot.data['kind'] as 'students' | 'teachers';
  readonly detailId = this.route.snapshot.paramMap.get('id');
  readonly institutions = signal<InstitutionDto[]>([]);
  readonly scope = signal<CoachingAdminReadScope | null>(null);
  readonly studentPage = signal<CoachingStudentRosterPage | null>(null);
  readonly teacherPage = signal<CoachingTeacherRosterPage | null>(null);
  readonly selectedStudent = signal<CoachingStudentRosterItem | null>(null);
  readonly selectedTeacher = signal<CoachingTeacherRosterItem | null>(null);
  readonly studentDetail = signal<CoachingAdminStudentDetail | null>(null);
  readonly studentHistory = signal<CoachingAdminStudentHistoryPage | null>(null);
  readonly studentHistoryLoading = signal(false);
  readonly studentHistoryExporting = signal(false);
  readonly historyTypeOptions: { value: CoachingStudentHistoryType; label: string }[] = [
    { value: 'Assignments', label: 'Ödevler' },
    { value: 'Exams', label: 'Sınavlar' },
    { value: 'Sessions', label: 'Seanslar' },
    { value: 'Goals', label: 'Hedefler' }
  ];
  readonly historyStatusOptions: Record<CoachingStudentHistoryType, { value: string; label: string }[]> = {
    Assignments: [{ value: 'Assigned', label: 'Atandı' }, { value: 'InProgress', label: 'Devam ediyor' }, { value: 'Submitted', label: 'Teslim edildi' }, { value: 'Graded', label: 'Değerlendirildi' }, { value: 'Cancelled', label: 'İptal edildi' }],
    Exams: [{ value: 'Result', label: 'Sonuç kaydı' }],
    Sessions: [{ value: 'NotRecorded', label: 'Katılım işlenmedi' }, { value: 'Present', label: 'Katıldı' }, { value: 'Absent', label: 'Katılmadı' }, { value: 'Late', label: 'Geç katıldı' }, { value: 'Excused', label: 'Mazeretli' }, { value: 'Cancelled', label: 'İptal edildi' }],
    Goals: [{ value: 'InProgress', label: 'Devam ediyor' }, { value: 'Completed', label: 'Tamamlandı' }]
  };
  readonly teacherAnalytics = signal<TeacherCoachingAnalytics | null>(null);
  readonly teacherStudents = signal<CoachingStudentRosterPage | null>(null);
  readonly teacherLookupResults = signal<CoachingTeacherRosterItem[]>([]);
  readonly teacherLookupPage = signal(1);
  readonly teacherLookupTotalCount = signal(0);
  readonly teacherLookupLoading = signal(false);
  readonly teacherLookupError = signal<string | null>(null);
  readonly savingMembership = signal(false);
  readonly loading = signal(false);
  readonly error = signal<string | null>(null);
  private requestId = 0;
  private studentHistoryRequestId = 0;
  private teacherStudentsRequestId = 0;
  private teacherLookupRequestId = 0;
  institutionId = this.route.snapshot.queryParamMap.get('institutionId') ?? '';
  institutionSearch = '';
  search = '';
  teacherInviteEmail = '';
  studentInviteEmail = '';
  studentInviteTeacherUserId = '';
  teacherLookupSearch = '';
  teacherFilterUserId = '';
  editingGradeLevel: number | null = null;
  editingTeacherUserId = '';
  gradeLevelFilter: number | null = null;
  /** E3 #14: the education status the institution sets; a non-student status has no grade. */
  editingStage: EducationStage | '' = ''; private savedStage: EducationStage | '' = '';
  readonly educationStages = EDUCATION_STAGES; readonly gradesFor = gradesFor; readonly isStudentStage = isStudentStage; readonly educationLabel = educationLabel;
  readonly clearsSchoolText = 'Öğrenci olmayan bir eğitim durumu seçilirse öğrencinin sınıf, okul ve şube bilgisi silinir.';
  editingClearsSchool() { return isStudentStage(this.savedStage) && this.editingStage !== '' && !isStudentStage(this.editingStage); }
  /** E3 re-check: lise -> ortaokul drops the stored lise and branch on the server; said first, as on Profilim. */
  readonly dropsLiseText = 'Lise öğrencisi ortaokula geçirilirse kayıtlı okul ve şube bilgisi silinir.';
  editingClearsSchoolNotice() {
    return this.editingClearsSchool() ? this.clearsSchoolText
      : this.savedStage === 'high' && this.editingStage === 'middle' ? this.dropsLiseText : null;
  }
  /** Sets the education editor from the selected student (status choice and grade). */
  resetEducationEditor(student: CoachingStudentRosterItem | null) {
    this.editingGradeLevel = student?.gradeLevel ?? null;
    this.editingStage = this.savedStage = stageOf(student?.educationStatus ?? (this.editingGradeLevel ? 'Student' : null), this.editingGradeLevel);
  }
  changeEditingStage(stage: EducationStage | '') {
    this.editingStage = stage;
    if (!gradesFor(stage).includes(Number(this.editingGradeLevel))) this.editingGradeLevel = null;
  }
  readonly gradeLevels = Array.from({ length: 12 }, (_, index) => index + 1);
  teacherStudentSearch = '';
  pageNumber = 1;
  teacherStudentPage = 1;
  studentHistoryType: CoachingStudentHistoryType = 'Assignments';
  studentHistoryPage = 1;
  studentHistoryFromDate = '';
  studentHistoryToDate = '';
  studentHistoryStatus = '';
  studentHistorySearch = '';

  ngOnInit(): void {
    if (!isPlatformBrowser(this.platformId)) return;
    this.service.getReadScope().subscribe({
      next: scope => {
        this.scope.set(scope);
        if (scope.isGlobal) this.loadInstitutions();
        else this.institutionId = scope.institutionId ?? '';
        if (this.institutionId) {
          if (this.detailId) this.loadDetail(this.detailId);
          else this.loadPage();
        }
      },
      error: () => this.error.set('Koçluk yönetim kapsamı yüklenemedi. Sayfayı yenileyip yeniden deneyin.')
    });
  }

  loadInstitutions(): void {
    this.institutionService.getAll(1, 100, this.institutionSearch.trim(), true).subscribe({
      next: page => this.institutions.set(page.items ?? []),
      error: () => this.error.set('Kurumlar yüklenemedi. Sayfayı yenileyip yeniden deneyin.')
    });
  }

  selectedInstitutionName(): string {
    return this.institutions().find(item => item.id === this.institutionId)?.name ?? 'Seçili kurum';
  }

  totalCount(): number {
    return this.kind === 'students' ? this.studentPage()?.totalCount ?? 0 : this.teacherPage()?.totalCount ?? 0;
  }

  onInstitutionChange(): void {
    this.financeVisible.set(false);
    ++this.requestId;
    ++this.teacherStudentsRequestId;
    ++this.teacherLookupRequestId;
    this.studentPage.set(null);
    this.teacherPage.set(null);
    this.selectedStudent.set(null);
    this.selectedTeacher.set(null);
    this.studentDetail.set(null);
    this.studentHistory.set(null);
    this.studentHistoryLoading.set(false);
    ++this.studentHistoryRequestId;
    this.teacherAnalytics.set(null);
    this.teacherStudents.set(null);
    this.teacherLookupResults.set([]);
    this.teacherLookupPage.set(1);
    this.teacherLookupTotalCount.set(0);
    this.teacherLookupError.set(null);
    this.teacherLookupLoading.set(false);
    this.teacherLookupSearch = '';
    this.teacherFilterUserId = '';
    this.editingGradeLevel = null; this.editingStage = this.savedStage = '';
    this.editingTeacherUserId = '';
    this.studentInviteTeacherUserId = '';
    this.search = '';
    this.gradeLevelFilter = null;
    this.loading.set(false);
    this.error.set(null);
    if (this.detailId) this.backToList();
    else if (this.institutionId) this.loadPage();
  }

  retryCurrent(): void {
    if (this.detailId) this.loadDetail(this.detailId);
    else this.loadPage(this.pageNumber);
  }

  loadPage(page = 1): void {
    if (!this.institutionId) return;
    const requestId = ++this.requestId;
    this.loading.set(true);
    this.error.set(null);
    const result: Observable<CoachingStudentRosterPage | CoachingTeacherRosterPage> = this.kind === 'students'
      ? this.gradeLevelFilter === null && !this.teacherFilterUserId
        ? this.service.getStudentRoster(this.institutionId, page, this.search)
        : this.service.getStudentRoster(this.institutionId, page, this.search, this.teacherFilterUserId || undefined, this.gradeLevelFilter ?? undefined)
      : this.service.getTeacherRoster(this.institutionId, page, this.search);
    result.subscribe({
      next: value => {
        if (requestId !== this.requestId) return;
        this.pageNumber = page;
        if (this.kind === 'students') this.studentPage.set(value as CoachingStudentRosterPage);
        else this.teacherPage.set(value as CoachingTeacherRosterPage);
        this.loading.set(false);
      },
      error: () => {
        if (requestId !== this.requestId) return;
        this.error.set('Liste yüklenemedi. Sayfayı yenileyip yeniden deneyin.');
        this.loading.set(false);
      }
    });
  }

  loadDetail(id: string): void {
    if (!this.institutionId) return;
    const requestId = ++this.requestId;
    ++this.studentHistoryRequestId;
    this.studentHistory.set(null);
    this.studentHistoryLoading.set(false);
    this.studentHistoryType = 'Assignments';
    this.studentHistoryPage = 1;
    this.loading.set(true);
    this.error.set(null);
    if (this.kind === 'students') {
      forkJoin({
        roster: this.service.getStudentRoster(this.institutionId, 1, id),
        detail: this.service.getStudentDetail(id)
      }).subscribe({
        next: result => {
          if (requestId !== this.requestId) return;
          this.selectedStudent.set(result.roster.students.find(item => item.userId === id) ?? null);
          this.studentDetail.set(this.selectedStudent() ? result.detail : null);
          this.resetEducationEditor(this.selectedStudent());
          this.editingTeacherUserId = this.selectedStudent()?.teacherUserId ?? '';
          if (!this.selectedStudent()) this.error.set('Öğrenci bu kurumda bulunamadı.');
          else this.loadStudentHistory(1);
          this.loading.set(false);
        },
        error: () => { if (requestId === this.requestId) { this.error.set('Öğrenci ayrıntısı yüklenemedi. Sayfayı yenileyip yeniden deneyin.'); this.loading.set(false); } }
      });
    } else {
      forkJoin({
        roster: this.service.getTeacherRoster(this.institutionId, 1, id),
        analytics: this.service.getTeacherAnalytics(id),
        students: this.service.getStudentRoster(this.institutionId, 1, '', id)
      }).subscribe({
        next: result => {
          if (requestId !== this.requestId) return;
          this.selectedTeacher.set(result.roster.teachers.find(item => item.userId === id) ?? null);
          this.teacherAnalytics.set(this.selectedTeacher() ? result.analytics : null);
          this.teacherStudents.set(this.selectedTeacher() ? result.students : null);
          if (!this.selectedTeacher()) this.error.set('Öğretmen bu kurumda bulunamadı.');
          this.loading.set(false);
        },
        error: () => { if (requestId === this.requestId) { this.error.set('Öğretmen ayrıntısı yüklenemedi. Sayfayı yenileyip yeniden deneyin.'); this.loading.set(false); } }
      });
    }
  }

  loadTeacherStudents(page: number): void {
    if (!this.institutionId || !this.detailId) return;
    const requestId = ++this.teacherStudentsRequestId;
    this.error.set(null);
    this.service.getStudentRoster(this.institutionId, page, this.teacherStudentSearch, this.detailId).subscribe({
      next: result => { if (requestId === this.teacherStudentsRequestId) { this.teacherStudentPage = page; this.teacherStudents.set(result); } },
      error: () => { if (requestId === this.teacherStudentsRequestId) this.error.set('Öğrenci listesi yüklenemedi. Sayfayı yenileyip yeniden deneyin.'); }
    });
  }

  canManageMemberships(): boolean {
    const user = this.authService.userProfile();
    if (this.scope()?.isGlobal === true) return !!this.institutionId && user?.roles.includes('SystemAdmin') === true;
    return this.scope()?.isGlobal === false
      && (user?.roles.includes('InstitutionAdmin') === true || user?.roles.includes('InstitutionOwner') === true);
  }

  private membershipInstitutionId(): string | undefined {
    return this.scope()?.isGlobal ? this.institutionId : undefined;
  }

  searchInstitutionTeachers(page = 1): void {
    if (!this.institutionId) return;
    const requestId = ++this.teacherLookupRequestId;
    this.teacherLookupLoading.set(true);
    this.teacherLookupError.set(null);
    this.service.getTeacherRoster(this.institutionId, page, this.teacherLookupSearch.trim()).subscribe({
      next: response => {
        if (requestId !== this.teacherLookupRequestId) return;
        const selectedTeacherIds = new Set([
          this.editingTeacherUserId,
          this.teacherFilterUserId,
          this.studentInviteTeacherUserId
        ].filter(Boolean));
        const previouslySelected = this.teacherLookupResults().filter(teacher =>
          selectedTeacherIds.has(teacher.userId)
          && !response.teachers.some(result => result.userId === teacher.userId));
        this.teacherLookupResults.set([...previouslySelected, ...response.teachers]);
        this.teacherLookupPage.set(page);
        this.teacherLookupTotalCount.set(response.totalCount);
        this.teacherLookupLoading.set(false);
      },
      error: () => {
        if (requestId !== this.teacherLookupRequestId) return;
        this.teacherLookupError.set('Öğretmen listesi yüklenemedi. Yeniden deneyin.');
        this.teacherLookupLoading.set(false);
      }
    });
  }

  nextTeacherLookupPage(): void {
    if (this.teacherLookupLoading() || this.teacherLookupPage() * 25 >= this.teacherLookupTotalCount()) return;
    this.searchInstitutionTeachers(this.teacherLookupPage() + 1);
  }

  hasTeacherLookupResult(teacherUserId: string): boolean {
    return this.teacherLookupResults().some(teacher => teacher.userId === teacherUserId);
  }

  sendTeacherInvitation(): void {
    const teacherEmail = this.teacherInviteEmail.trim();
    if (!this.canManageMemberships() || !teacherEmail || this.savingMembership()) return;
    this.savingMembership.set(true);
    this.membershipService.inviteTeacher({ teacherEmail }, this.membershipInstitutionId()).subscribe({
      next: () => {
        this.savingMembership.set(false);
        if (this.teacherInviteEmail.trim() === teacherEmail) this.teacherInviteEmail = '';
        this.toaster.success('Öğretmen daveti gönderildi. Kabul edildiğinde öğretmen kurum listesinde görünecek.');
        this.loadPage(this.pageNumber);
      },
      error: () => {
        this.savingMembership.set(false);
        this.toaster.error('Öğretmen daveti gönderilemedi. E-posta adresini ve bekleyen davetleri kontrol edip yeniden deneyin.');
      }
    });
  }

  sendStudentInvitation(): void {
    const studentEmail = this.studentInviteEmail.trim();
    if (!this.canManageMemberships() || !studentEmail || this.savingMembership()) return;
    const teacherUserId = this.studentInviteTeacherUserId || undefined;
    this.savingMembership.set(true);
    this.membershipService.inviteStudent({ studentEmail, ...(teacherUserId ? { teacherUserId } : {}) }, this.membershipInstitutionId()).subscribe({
      next: () => {
        this.savingMembership.set(false);
        if (this.studentInviteEmail.trim() === studentEmail) this.studentInviteEmail = '';
        if (this.studentInviteTeacherUserId === (teacherUserId ?? '')) this.studentInviteTeacherUserId = '';
        this.toaster.success('Öğrenci daveti gönderildi. Kabul edildiğinde öğrenci kurum listesinde görünecek.');
        this.loadPage(this.pageNumber);
      },
      error: () => {
        this.savingMembership.set(false);
        this.toaster.error('Öğrenci daveti gönderilemedi. E-posta adresini ve bekleyen davetleri kontrol edip yeniden deneyin.');
      }
    });
  }

  async saveStudentMembership(): Promise<void> {
    const student = this.selectedStudent(); const stage = this.editingStage;
    if (!this.canManageMemberships() || !student || !stage || this.savingMembership()
      || isStudentStage(stage) && !gradesFor(stage).includes(Number(this.editingGradeLevel))) return;
    const education = educationRequest(stage, this.editingGradeLevel);
    const gradeLevel = education.gradeLevel;
    const teacherUserId = this.editingTeacherUserId || null;
    // E3 #14: a non-student status clears the grade, school and branch; the admin is told first.
    const notice = this.editingClearsSchoolNotice();
    if (notice && !await this.toaster.confirm(`${notice} Kaydedilsin mi?`)) return;
    if (this.savingMembership() || this.selectedStudent()?.userId !== student.userId) return;
    this.savingMembership.set(true);
    this.membershipService.updateStudent(student.userId, {
      ...education,
      teacherUserId
    }, this.membershipInstitutionId()).subscribe({
      next: () => {
        this.savingMembership.set(false);
        const teacher = this.teacherLookupResults().find(item => item.userId === teacherUserId);
        this.selectedStudent.set({
          ...student,
          gradeLevel, educationStatus: education.educationStatus,
          teacherUserId,
          teacherName: teacher ? `${teacher.firstName} ${teacher.lastName}` : teacherUserId ? student.teacherName : null
        });
        this.toaster.success('Öğrencinin eğitim durumu ve öğretmen ataması güncellendi.');
        this.loadPage(this.pageNumber);
      },
      error: () => {
        this.savingMembership.set(false);
        this.toaster.error('Öğrenci üyeliği güncellenemedi. Seçilen öğretmenin hâlâ bu kurumda olduğunu kontrol edin.');
      }
    });
  }

  async removeStudentFromInstitution(student: CoachingStudentRosterItem): Promise<void> {
    if (!this.canManageMemberships()) return;
    const confirmed = await this.toaster.confirm(
      `${student.firstName} ${student.lastName} kurumdan çıkarılacak. Hesabı veya koçluk geçmişi silinmez. Devam edilsin mi?`,
      { title: 'Öğrenciyi kurumdan çıkar', confirmText: 'Kurumdan çıkar', cancelText: 'Vazgeç' }
    );
    if (!confirmed || this.savingMembership()) return;
    this.savingMembership.set(true);
    this.membershipService.removeStudent(student.userId, this.membershipInstitutionId()).subscribe({
      next: () => {
        this.savingMembership.set(false);
        this.toaster.success('Öğrenci kurum üyeliğinden çıkarıldı; hesabı ve koçluk geçmişi korunuyor.');
        if (this.detailId === student.userId) this.backToList();
        else this.loadPage(this.pageNumber);
      },
      error: () => {
        this.savingMembership.set(false);
        this.toaster.error('Öğrenci kurumdan çıkarılamadı. Yeniden deneyin.');
      }
    });
  }

  async removeTeacherFromInstitution(teacher: CoachingTeacherRosterItem): Promise<void> {
    if (!this.canManageMemberships()) return;
    const confirmed = await this.toaster.confirm(
      `${teacher.firstName} ${teacher.lastName} kurumdan çıkarılacak ve aktif öğrenci atamaları sonlandırılacak. Hesabı veya koçluk geçmişi silinmez. Devam edilsin mi?`,
      { title: 'Öğretmeni kurumdan çıkar', confirmText: 'Kurumdan çıkar', cancelText: 'Vazgeç' }
    );
    if (!confirmed || this.savingMembership()) return;
    this.savingMembership.set(true);
    this.membershipService.removeTeacher(teacher.userId, this.membershipInstitutionId()).subscribe({
      next: () => {
        this.savingMembership.set(false);
        this.toaster.success('Öğretmen kurum üyeliğinden çıkarıldı; hesabı ve koçluk geçmişi korunuyor.');
        if (this.detailId === teacher.userId) this.backToList();
        else this.loadPage(this.pageNumber);
      },
      error: () => {
        this.savingMembership.set(false);
        this.toaster.error('Öğretmen kurumdan çıkarılamadı. Yeniden deneyin.');
      }
    });
  }

  selectStudentHistoryType(type: CoachingStudentHistoryType): void {
    this.studentHistoryType = type;
    this.studentHistoryStatus = '';
    this.loadStudentHistory(1);
  }

  applyStudentHistoryFilters(): void {
    if (this.studentHistoryFromDate && this.studentHistoryToDate && this.studentHistoryFromDate > this.studentHistoryToDate) {
      this.error.set('Başlangıç tarihi bitiş tarihinden sonra olamaz.');
      return;
    }
    this.loadStudentHistory(1);
  }

  async exportStudentHistory(): Promise<void> {
    const studentId = this.detailId;
    if (!studentId || !this.selectedStudent() || this.studentHistoryExporting()) return;
    if (this.studentHistoryFromDate && this.studentHistoryToDate && this.studentHistoryFromDate > this.studentHistoryToDate) {
      this.error.set('Başlangıç tarihi bitiş tarihinden sonra olamaz.');
      return;
    }
    const type = this.studentHistoryType;
    const filter = this.studentHistoryFilter();
    this.studentHistoryExporting.set(true);
    this.error.set(null);
    try {
      const records = await collectCoachingHistory((page, pageSize) =>
        this.service.getStudentHistory(studentId, type, page, pageSize, filter));
      downloadCoachingHistoryCsv(coachingHistoryCsv(records), `kocluk-${studentId}-${type.toLowerCase()}.csv`);
    } catch {
      this.error.set('Tam rapor indirilemedi. Kayıtlar değişmiş veya bağlantı kesilmiş olabilir; yeniden deneyin.');
    } finally {
      this.studentHistoryExporting.set(false);
    }
  }

  async printStudentHistory(): Promise<void> {
    const student = this.selectedStudent();
    if (!this.detailId || !student || this.studentHistoryExporting()) return;
    if (this.studentHistoryFromDate && this.studentHistoryToDate && this.studentHistoryFromDate > this.studentHistoryToDate) {
      this.error.set('Başlangıç tarihi bitiş tarihinden sonra olamaz.');
      return;
    }
    const target = window.open('', '_blank');
    if (!target) {
      this.error.set('Yazdırma penceresi açılamadı. Tarayıcınızın açılır pencere iznini kontrol edin.');
      return;
    }
    target.opener = null;
    const type = this.studentHistoryType;
    const filter = this.studentHistoryFilter();
    this.studentHistoryExporting.set(true);
    this.error.set(null);
    try {
      const records = await collectCoachingHistory((page, pageSize) =>
        this.service.getStudentHistory(student.userId, type, page, pageSize, filter));
      const label = this.historyTypeOptions.find(option => option.value === type)?.label ?? type;
      renderCoachingHistoryPrint(target, records, `${student.firstName} ${student.lastName}, ${label}, Koçluk geçmişi`);
    } catch {
      target.close();
      this.error.set('Tam rapor yazdırılamadı. Kayıtlar değişmiş veya bağlantı kesilmiş olabilir; yeniden deneyin.');
    } finally {
      this.studentHistoryExporting.set(false);
    }
  }

  private studentHistoryFilter() {
    return {
      ...(this.studentHistoryFromDate ? { fromDate: `${this.studentHistoryFromDate}T00:00:00.000Z` } : {}),
      ...(this.studentHistoryToDate ? { toDate: `${this.studentHistoryToDate}T23:59:59.999Z` } : {}),
      ...(this.studentHistoryStatus ? { status: this.studentHistoryStatus } : {}),
      ...(this.studentHistorySearch.trim() ? { search: this.studentHistorySearch.trim() } : {})
    };
  }

  loadStudentHistory(page: number): void {
    if (!this.institutionId || !this.detailId || !this.selectedStudent()) return;
    const requestId = ++this.studentHistoryRequestId;
    this.studentHistory.set(null);
    this.studentHistoryLoading.set(true);
    this.error.set(null);
    const filter = this.studentHistoryFilter();
    const request = Object.keys(filter).length
      ? this.service.getStudentHistory(this.detailId, this.studentHistoryType, page, 25, filter)
      : this.service.getStudentHistory(this.detailId, this.studentHistoryType, page, 25);
    request.subscribe({
      next: result => {
        if (requestId !== this.studentHistoryRequestId) return;
        this.studentHistoryPage = page;
        this.studentHistory.set(result);
        this.studentHistoryLoading.set(false);
      },
      error: () => {
        if (requestId !== this.studentHistoryRequestId) return;
        this.error.set('Öğrencinin koçluk geçmişi yüklenemedi. Sayfayı yenileyip yeniden deneyin.');
        this.studentHistoryLoading.set(false);
      }
    });
  }

  openDetail(id: string): void {
    void this.router.navigate(['/dashboard/coaching', this.kind, id], { queryParams: { institutionId: this.institutionId } });
  }

  backToList(): void {
    void this.router.navigate(['/dashboard/coaching', this.kind], { queryParams: { institutionId: this.institutionId } });
  }
}
