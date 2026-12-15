import { EXCEL_ACCEPT, blobBytes, saveXlsx, spreadsheetAsCsvText } from '../../../../../../../../src/app/shared/spreadsheet';
import { Component, computed, effect, inject, signal, untracked } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { CourseManagementService, CourseStudentAccount, StudentCsvImportCommit, StudentCsvImportPreview, StudentCsvImportRow, StudentGuardianLink } from '../../course-management.service';
import { courseStudentStatementPdf, courseStudentStatementRows, foldTurkishFileName } from '../../course-management-reports';
import { CoursePanelApi, PanelSentEmail, PanelStudentFilter, PanelStudentPage, PanelStudentRow, saveBlob } from '../panel-api.service';
import { CoursePanelState, fullRoomNotice, formatDate, formatDateTime, formatMoney, problemText, problemTextAsync, readHashQuery, writeHashQuery } from '../panel-state';
import { PanelConfirm } from '../panel-confirm';
import { LegacyImportComponent, legacySources } from './legacy-import.component';
import { StaffAuthService } from '../../../../auth/staff-auth.service';
import { ageOf, formatBirthDate } from '../student-age';

const RELATIONSHIPS = [{ value: 2, label: 'Annesi' }, { value: 3, label: 'Babası' }, { value: 4, label: 'Yasal vasisi' }, { value: 1, label: 'Velisi' }, { value: 5, label: 'Diğer' }];

/**
 * Öğrenciler: a searchable, filterable, sortable list in pages, and the student card (contact, guardians, groups,
 * e-mail switch, balance). Filters stay in the address. A teacher sees their own groups' students without contacts.
 * 23.11.2026: the owner selects students on the list and puts them into a group at once, moves a student from one group
 * to another in one step, and chooses a group for the students of a CSV file.
 */
@Component({
  selector: 'course-students-section',
  standalone: true,
  imports: [FormsModule, LegacyImportComponent],
  styleUrl: '../panel.scss',
  styles: `
    .who { display: inline-flex; align-items: center; gap: 12px; }
    .who .row-link { text-align: left; }
    .student-cards { display: none; list-style: none; margin: 0; padding: 0 12px 12px; flex-direction: column; gap: 10px; }
    .student-card { display: flex; align-items: center; gap: 12px; width: 100%; min-height: 64px; padding: 10px 12px; box-sizing: border-box;
      border: 1px solid var(--ds-line); border-radius: 14px; background: var(--ds-surface); color: var(--ds-text); font: inherit; text-align: left; cursor: pointer; }
    .student-card:hover { background: var(--ds-soft); }
    .student-card .avatar { width: 40px; height: 40px; font-size: 14px; }
    .sc-text { flex: 1 1 auto; min-width: 0; display: flex; flex-direction: column; gap: 2px; }
    .sc-text strong, .sc-text .muted { overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }
    .sc-text .muted { font-size: 13px; }
    .pick { width: 1%; }
    .pick input { width: 20px; height: 20px; margin: 0; cursor: pointer; }
    .bulk { display: flex; flex-wrap: wrap; align-items: flex-end; gap: 10px; padding: 12px 20px; border-bottom: 1px solid var(--ds-line); background: var(--ds-soft); }
    .bulk .field { flex: 1 1 220px; }
    .move { display: flex; flex-wrap: wrap; align-items: flex-end; gap: 8px; }
    .move .field { flex: 1 1 200px; }
    @container (max-width: 480px) {
      .table-wrap { display: none; }
      .student-cards { display: flex; }
      .filters { gap: 10px; padding: 14px 14px 10px; }
      .filters .field { flex: 1 1 calc(50% - 5px); min-width: 0; }
      .filters .field:first-child { flex-basis: 100%; }
    }
  `,
  template: `
    <header class="page-head">
      <div><h1>Öğrenciler</h1><p>{{ page()?.total ?? 0 }} öğrenci</p></div>
      @if (!state.readOnly()) {
        <div class="actions">
          @if (canImportFromProducts()) { <button type="button" class="btn-secondary" (click)="importOpen.set(!importOpen())">Başka üründen aktar</button> }
          <button type="button" class="btn-secondary" (click)="csvName.set(''); csvPreview.set(null); cardError.set(''); csvGroupId = ''; csvOpen.set(true)">Toplu ekle (Excel)</button>
          <button type="button" class="btn" (click)="openNew()">Öğrenci ekle</button>
        </div>
      }
    </header>
    @if (notice()) { <p class="notice" role="status">{{ notice() }}</p> }
    @if (error()) { <p class="alert" role="alert">{{ error() }}</p> }
    @if (importOpen()) { <div style="margin-bottom: 18px"><course-legacy-import (closed)="importOpen.set(false); load()" /></div> }
    @if (state.isOwner() && overdueTotal() > 0 && overdueChoice !== 'yes') {
      <div class="actions rise" style="margin-bottom: 16px">
        <button type="button" class="chip-note bad" (click)="overdueChoice = 'yes'; search()">{{ overdueTotal() }} öğrencinin ödemesi gecikmiş</button>
      </div>
    }

    <section class="card cq rise" style="--i: 1">
      <form class="filters" role="search" (ngSubmit)="search()">
        <label class="field">Ara<input name="q" [(ngModel)]="filter.q" placeholder="Ad, e-posta, telefon ya da veli adı"></label>
        <label class="field">Kurs<select name="course" [(ngModel)]="filter.courseId" (ngModelChange)="search()">
          <option value="">Tümü</option>@for (course of state.courses(); track course.id) { <option [value]="course.id">{{ course.name }}</option> }</select></label>
        <label class="field">Grup<select name="group" [(ngModel)]="filter.groupId" (ngModelChange)="search()">
          <option value="">Tümü</option>@for (group of groupsForCourse(); track group.id) { <option [value]="group.id">{{ group.name }}</option> }</select></label>
        @if (state.isOwner()) {
          <label class="field">Öğretmen<select name="teacher" [(ngModel)]="filter.teacherId" (ngModelChange)="search()">
            <option value="">Tümü</option>@for (teacher of state.teachers(); track teacher.userId) { <option [value]="teacher.userId">{{ state.teacherName(teacher.userId) }}</option> }</select></label>
          <label class="field">Borç<select name="overdue" [(ngModel)]="overdueChoice" (ngModelChange)="search()">
            <option value="">Tümü</option><option value="yes">Gecikmiş borcu olan</option><option value="no">Gecikmiş borcu olmayan</option></select></label>
          <label class="field">Durum<select name="status" [(ngModel)]="filter.status" (ngModelChange)="search()">
            <option value="active">Etkin</option><option value="trial">Deneme öğrencileri</option><option value="archived">Arşivde</option><option value="all">Tümü</option></select></label>
        }
        <button type="submit" class="btn-secondary">Ara</button>
        @if (hasFilters()) { <button type="button" class="btn-quiet" (click)="clear()">Filtreleri temizle</button> }
      </form>
      @if (page(); as result) {
        @if (result.items.length) {
          @if (selected().length) {
            <div class="bulk" role="region" aria-label="Seçilen öğrenciler">
              <strong>{{ selected().length }} öğrenci seçildi</strong>
              <label class="field">Gruba ekle<select name="bulkGroup" [(ngModel)]="bulkGroupId">
                <option value="">Grup seçin</option>@for (group of state.groups(); track group.id) { <option [value]="group.id">{{ group.courseName }}, {{ group.name }}</option> }</select></label>
              <button type="button" class="btn" (click)="addSelectedToGroup()" [disabled]="!bulkGroupId || busy()">Gruba ekle</button>
              <button type="button" class="btn-quiet" (click)="selected.set([])">Seçimi temizle</button>
            </div>
          }
          <div class="table-wrap">
            <table>
              <thead><tr>
                @if (canPick()) { <th scope="col" class="pick"><input type="checkbox" [checked]="allPicked(result.items)" (change)="pickAll(result.items, $any($event.target).checked)"
                  aria-label="Bu sayfadaki öğrencilerin hepsini seç"></th> }
                <th scope="col"><button type="button" class="sort" (click)="toggleSort('name')" [attr.aria-label]="'Ada göre sırala'">Öğrenci {{ sortMark('name') }}</button></th>
                <th scope="col">Gruplar</th>
                @if (state.isOwner()) { <th scope="col">Veli</th><th scope="col" class="right">Gecikmiş borç</th> }
                <th scope="col"><button type="button" class="sort" (click)="toggleSort('created')">Kayıt {{ sortMark('created') }}</button></th>
              </tr></thead>
              <tbody>
                @for (student of result.items; track student.id) {
                  <tr class="clickable" (click)="openCard(student)">
                    @if (canPick()) { <td class="pick" (click)="$event.stopPropagation()"><input type="checkbox" [checked]="isPicked(student.id)" [disabled]="!student.isActive"
                      (change)="pick(student.id, $any($event.target).checked)" [attr.aria-label]="student.displayName + ' öğrencisini seç'"></td> }
                    <th scope="row"><span class="who"><span class="avatar" [class]="'avatar ' + tone(student.displayName)" aria-hidden="true">{{ initials(student.displayName) }}</span>
                      <span><button type="button" class="row-link" (click)="$event.stopPropagation(); openCard(student)">{{ student.displayName }}</button>
                        @if (age(student.birthDate) !== null) { <span class="muted" style="font-weight: 400; margin-left: 6px">{{ age(student.birthDate) }} yaş</span> }</span></span>
                      @if (student.isTrial) { <span class="badge warn">Deneme</span> }
                      @if (student.isTrial && canConvertTrial(student)) {
                        <button type="button" class="btn-quiet btn-small" [disabled]="busy()" (click)="$event.stopPropagation(); convertTrial(student)">Kayda çevir</button>
                      }
                      @if (!student.isActive) { <span class="badge">Arşivde</span> }
                      @if (student.emailsMuted) { <span class="badge">E-posta kapalı</span> }</th>
                    <td>{{ groupNames(student) }}</td>
                    @if (state.isOwner()) {
                      <td>@if (student.guardianCount === 0) { <span class="badge warn">Veli yok</span> } @else if (student.guardianWithoutEmail) { <span class="badge warn">E-postası eksik</span> } @else { {{ student.guardianCount === 1 ? '1 veli' : student.guardianCount + ' veli' }} }</td>
                      <td class="right num">@if (student.overdueAmount) { <span class="badge bad">{{ money(student.overdueAmount) }}</span> } @else { – }</td>
                    }
                    <td class="num">{{ date(student.createdAt) }}</td>
                  </tr>
                }
              </tbody>
            </table>
          </div>
          <!-- On a phone the table becomes a list of cards (21.11.2026 B design). -->
          <ul class="student-cards">
            @for (student of result.items; track student.id) {
              <li><button type="button" class="student-card" (click)="openCard(student)">
                <span [class]="'avatar ' + tone(student.displayName)" aria-hidden="true">{{ initials(student.displayName) }}</span>
                <span class="sc-text"><strong>{{ student.displayName }}@if (age(student.birthDate) !== null) { <span class="muted" style="font-weight: 400"> · {{ age(student.birthDate) }} yaş</span> }</strong><span class="muted">{{ groupNames(student) }}</span></span>
                @if (student.isTrial) { <span class="badge warn">Deneme</span> }
                @else if (state.isOwner() && student.overdueAmount) { <span class="badge bad num">{{ money(student.overdueAmount) }}</span> }
                @else if (state.isOwner() && student.guardianCount === 0) { <span class="badge warn">Veli yok</span> }
                @else if (!student.isActive) { <span class="badge">Arşivde</span> }
              </button></li>
            }
          </ul>
          <nav class="pager" aria-label="Öğrenci sayfaları">
            <span class="num">{{ result.skip + 1 }}–{{ result.skip + result.items.length }} / {{ result.total }}</span>
            <div class="actions">
              <label class="sr-only" for="page-size">Sayfa başına</label>
              <select id="page-size" class="btn-secondary btn-small" [(ngModel)]="filter.take" (ngModelChange)="search()">
                <option [ngValue]="25">25 / sayfa</option><option [ngValue]="50">50 / sayfa</option><option [ngValue]="100">100 / sayfa</option></select>
              <button type="button" class="btn-secondary btn-small" (click)="move(-1)" [disabled]="result.skip === 0">Önceki</button>
              <button type="button" class="btn-secondary btn-small" (click)="move(1)" [disabled]="result.skip + result.take >= result.total">Sonraki</button>
            </div>
          </nav>
        } @else {
          <p class="empty">{{ hasFilters() ? 'Bu filtrelere uyan öğrenci yok.' : state.isOwner() ? 'Henüz öğrenci yok. Öğrenci ekleyin ya da Excel ile toplu yükleyin.' : 'Size atanmış öğrenci yok. Öğrenci ekleyebilir ya da Excel ile toplu yükleyebilirsiniz.' }}</p>
        }
      } @else if (!error()) { <p class="empty" role="status">Yükleniyor…</p> }
    </section>

    @if (editing(); as form) {
      <div class="dialog-backdrop" (click)="closeCard()" (keydown.escape)="closeCard()">
        <section class="dialog" role="dialog" aria-modal="true" aria-labelledby="student-card-title" (click)="$event.stopPropagation()">
          <h2 id="student-card-title">{{ form.id ? form.displayName || 'Öğrenci' : 'Yeni öğrenci' }}</h2>
          @if (cardError()) { <p class="alert" role="alert">{{ cardError() }}</p> }
          @if (canEditContact(form)) {
            <div class="form-grid">
              <label class="field">Ad soyad<input [(ngModel)]="form.displayName" maxlength="200" [disabled]="state.readOnly()"></label>
              <label class="field">E-posta<input type="email" [(ngModel)]="form.email" maxlength="320" [disabled]="state.readOnly()"></label>
              <label class="field">Telefon<input type="tel" [(ngModel)]="form.phoneNumber" maxlength="40" [disabled]="state.readOnly()"></label>
              <label class="field">Doğum tarihi<input type="date" [(ngModel)]="form.birthDate" [disabled]="state.readOnly()"></label>
            </div>
            <label class="check"><input type="checkbox" [(ngModel)]="form.isTrial" [disabled]="state.readOnly()">Deneme dersi öğrencisi (henüz kayıt olmadı; ücret beklenmez)</label>
          }
          @if (!form.id) {
            <div class="form-grid">
              <label class="field">Grup (isteğe bağlı)<select [(ngModel)]="form.groupId" [disabled]="state.readOnly()">
                <option value="">Seçilmedi</option>
                @for (group of assignableGroups(); track group.id) { <option [value]="group.id">{{ group.courseName }}, {{ group.name }}</option> }</select>
                @if (!state.isOwner()) { <span class="hint">Grup seçmezseniz öğrenci sizin birebir öğrenciniz olur.</span> }
              </label>
              @if (state.isOwner()) {
                <label class="field">Birebir öğretmeni (isteğe bağlı)<select [(ngModel)]="form.oneToOneTeacherUserId" [disabled]="state.readOnly()">
                  <option value="">Birebir ders almıyor</option>
                  @for (teacher of state.teachers(); track teacher.userId) { <option [value]="teacher.userId">{{ state.teacherName(teacher.userId) }}</option> }</select></label>
              }
            </div>
          }
          @if (form.id) {
            <section class="stack" style="gap: 10px">
              <h3>Gruplar</h3>
              @if (!form.groupIds.length) { <p class="muted" style="margin: 0">Henüz bir gruba kayıtlı değil.</p> }
              @for (groupId of form.groupIds; track groupId) {
                <div class="actions" style="justify-content: space-between"><span>{{ groupLabel(groupId, form.groups) }}</span>
                  @if (state.isOwner() && !state.readOnly()) {
                    <span class="actions">
                      <button type="button" class="btn-quiet btn-small" [disabled]="busy() || !openGroups(form.groupIds).length" (click)="movingFrom.set(groupId); moveGroupId = ''"
                        [attr.aria-label]="groupLabel(groupId, form.groups) + ' grubundan başka gruba taşı'">Başka gruba taşı</button>
                      <button type="button" class="btn-quiet btn-small" [disabled]="busy()" (click)="leaveGroup(groupId)"
                        [attr.aria-label]="groupLabel(groupId, form.groups) + ' grubundan çıkar'">Gruptan çıkar</button></span>
                  }</div>
                @if (movingFrom() === groupId) {
                  <div class="move">
                    <label class="field">Yeni grubu<select [(ngModel)]="moveGroupId">
                      <option value="">Grup seçin</option>@for (group of openGroups(form.groupIds); track group.id) { <option [value]="group.id">{{ group.courseName }}, {{ group.name }}</option> }</select></label>
                    <button type="button" class="btn-secondary" (click)="moveGroup(groupId)" [disabled]="!moveGroupId || busy()">Taşı</button>
                    <button type="button" class="btn-quiet" (click)="movingFrom.set('')">Vazgeç</button>
                  </div>
                }
              }
              @if (state.isOwner() && !state.readOnly()) {
                <div class="actions"><label class="field" style="flex: 1">Gruba ekle<select [(ngModel)]="enrollGroupId">
                  <option value="">Grup seçin</option>@for (group of openGroups(form.groupIds); track group.id) { <option [value]="group.id">{{ group.courseName }}, {{ group.name }}</option> }</select></label>
                  <button type="button" class="btn-secondary" style="align-self: flex-end" (click)="enroll()" [disabled]="!enrollGroupId || busy()">Ekle</button></div>
              }
            </section>
            @if (state.isOwner()) {
              <section class="stack" style="gap: 10px">
                <h3>Birebir ders</h3>
                <p class="muted" style="margin: 0">Birebir ders alıyorsa öğretmenini seçin; o öğretmen bu öğrenciyi kendi listesinde görür ve ona ders açabilirsiniz.</p>
                <label class="field">Birebir öğretmeni<select [ngModel]="form.oneToOneTeacherUserId" (ngModelChange)="setSolo($event)" [disabled]="state.readOnly() || busy()">
                  <option value="">Birebir ders almıyor</option>
                  @for (teacher of state.teachers(); track teacher.userId) { <option [value]="teacher.userId">{{ state.teacherName(teacher.userId) }}</option> }</select></label>
              </section>
            }
            @if (state.isOwner() || form.createdByMe) {
              <section class="stack" style="gap: 10px">
                <h3>Veliler</h3>
                @for (guardian of guardians(); track guardian.id) {
                  <div class="actions" style="justify-content: space-between">
                    <div><strong>{{ guardian.displayName }}</strong>, {{ relationLabel(guardian.relationship) }}<br>
                      <span [class.muted]="guardian.email" [style.color]="guardian.email ? null : 'var(--ds-danger)'">{{ guardian.email ?? 'E-posta adresi yok; e-posta gönderilemez.' }}</span></div>
                    @if (!state.readOnly()) { <button type="button" class="btn-quiet" (click)="unlink(guardian)">Kaldır</button> }
                  </div>
                } @empty { <p class="muted" style="margin: 0">Veli eklenmemiş.</p> }
                @if (!state.readOnly()) {
                  <div class="form-grid">
                    <label class="field">Veli adı<input [(ngModel)]="guardian.displayName" maxlength="200"></label>
                    <label class="field">Yakınlığı<select [(ngModel)]="guardian.relationship">@for (item of relationships; track item.value) { <option [ngValue]="item.value">{{ item.label }}</option> }</select></label>
                    <label class="field">E-posta<input type="email" [(ngModel)]="guardian.email" maxlength="320"></label>
                    <label class="field">Telefon<input type="tel" [(ngModel)]="guardian.phoneNumber" maxlength="40"></label>
                  </div>
                  <div><button type="button" class="btn-secondary" (click)="addGuardian()" [disabled]="!guardian.displayName.trim() || busy()">Veli ekle</button></div>
                }
              </section>
            }
            @if (state.isOwner()) {
              <section class="stack" style="gap: 6px">
                <h3>E-postalar</h3>
                <label class="check"><input type="checkbox" [ngModel]="!form.emailsMuted" (ngModelChange)="mute(!$event)" [disabled]="state.readOnly() || busy()">Bu öğrenci ve velileri kurumun e-postalarını alsın</label>
                @if (emails().length) { <p class="muted" style="margin: 0">Son e-posta {{ dateTime(emails()[0].processedAt!) }}: {{ emails()[0].subject ?? emails()[0].skipReason }}</p> }
              </section>
              @if (account(); as balance) {
                <section class="stack" style="gap: 6px">
                  <h3>Hesap</h3>
                  <p style="margin: 0">Bakiye <strong class="num">{{ money(balance.balance) }}</strong>, toplam tahsilat <span class="num">{{ money(balance.totalPayments) }}</span>.</p>
                  <!-- The student's statement, moved from the earlier screen (21.11.2026). -->
                  <div style="display: flex; gap: 8px; flex-wrap: wrap; align-items: center">
                    <button type="button" class="btn-secondary btn-small" (click)="statementCsv(balance)">Ekstreyi indir (Excel)</button>
                    <button type="button" class="btn-secondary btn-small" (click)="statementPdf(balance)" [disabled]="busy()">Ekstreyi indir (PDF)</button>
                  </div>
                </section>
              }
            }
          }
          <div class="dialog-actions">
            @if (form.id && state.isOwner() && !state.readOnly()) {
              <button type="button" class="btn-quiet" (click)="archive()">{{ form.isActive ? 'Arşive kaldır' : 'Yeniden etkinleştir' }}</button>
            }
            @if (form.id && form.isTrial && canEditContact(form) && !state.readOnly()) {
              <button type="button" class="btn-secondary" [disabled]="busy()" (click)="convertTrial(form)">Kayda çevir</button>
            }
            <button type="button" class="btn-secondary" (click)="closeCard()">Kapat</button>
            @if (canEditContact(form) && !state.readOnly()) {
              <button type="button" class="btn" (click)="save()" [disabled]="!form.displayName.trim() || busy()">Kaydet</button>
            }
          </div>
        </section>
      </div>
    }

    @if (csvOpen()) {
      <div class="dialog-backdrop" (click)="csvOpen.set(false)">
        <section class="dialog" role="dialog" aria-modal="true" aria-labelledby="csv-title" (click)="$event.stopPropagation()">
          <h2 id="csv-title">Excel ile toplu öğrenci ekleme</h2>
          <p class="muted" style="margin: 0">İlk satır başlık olsun; yalnız <strong>ad</strong> sütunu zorunlu. Önce önizleme gösterilir; aynı kişiler iki kez eklenmez.</p>
          <div><button type="button" class="btn-secondary btn-small" (click)="studentTemplate()">Şablonu indir (Excel)</button></div>
          <p class="muted" style="margin: 0; font-size: 13px">{{ state.isOwner()
            ? 'Grup, öğretmen ve veli sütunları isteğe bağlı. Grup adını panelde yazdığı gibi yazın; iki kursta aynı adlı grup varsa “Kurs adı / Grup adı” yazın. Öğretmen sütununa birebir öğretmenin adını ya da e-postasını yazın.'
            : 'Grup sütununa yalnız kendi gruplarınızı yazabilirsiniz; grubu boş kalan öğrenci sizin birebir öğrenciniz olur.' }}</p>
          <div class="file-pick">
            <input id="csv-file" class="file-pick__input" type="file" [accept]="excelAccept" (change)="pickCsv($event)">
            <label for="csv-file" class="btn-secondary file-pick__button">Dosya seç</label>
            <span class="file-pick__name" aria-live="polite">{{ csvName() || 'Dosya seçilmedi' }}</span>
          </div>
          @if (csvPreview(); as preview) {
            <p>{{ preview.readyCount }} eklenecek, {{ preview.duplicateCount + preview.importedCount }} zaten var, {{ preview.invalidCount }} hatalı.</p>
            @if (preview.invalidCount) {
              <ul>@for (row of invalidRows(); track row.rowNumber) { <li>{{ row.rowNumber }}. satır: {{ row.error }}</li> }</ul>
              <p class="banner" style="margin: 0">Hatalı satırları dosyada düzeltip dosyayı yeniden seçin; hatalı satır varken öğrenci eklenmez.</p>
            } @else if (preview.duplicateCount + preview.importedCount) {
              <p class="muted" style="margin: 0">Zaten kayıtlı öğrenciler atlanır, yeniden eklenmez.</p>
            }
            @if (readyRows().length) {
              <!-- The names to be added, so Turkish letters can be checked before saving (20.11.2026 live test). -->
              <div class="csv-preview">
                <table class="table">
                  <caption class="muted">Eklenecekler{{ preview.readyCount > readyRows().length ? ' (ilk ' + readyRows().length + ')' : '' }}</caption>
                  <thead><tr>
                    <th scope="col">Ad</th><th scope="col">E-posta</th><th scope="col">Telefon</th>
                    @if (previewColumns().group) { <th scope="col">Grup</th> }
                    @if (previewColumns().teacher) { <th scope="col">Öğretmen</th> }
                    @if (previewColumns().guardian) { <th scope="col">Veli</th> }
                    @if (previewColumns().birthDate) { <th scope="col">Doğum tarihi</th> }
                    @if (previewColumns().trial) { <th scope="col">Deneme</th> }
                  </tr></thead>
                  <tbody>@for (row of readyRows(); track row.rowNumber) {
                    <tr>
                      <td>{{ row.displayName }}</td><td>{{ row.email ?? '–' }}</td><td class="num">{{ row.phoneNumber ?? '–' }}</td>
                      @if (previewColumns().group) { <td>{{ row.groupName || '–' }}</td> }
                      @if (previewColumns().teacher) { <td>{{ row.teacherName || '–' }}</td> }
                      @if (previewColumns().guardian) { <td>{{ formatGuardian(row) }}</td> }
                      @if (previewColumns().birthDate) { <td class="num">{{ birthDate(row.birthDate) || '–' }}</td> }
                      @if (previewColumns().trial) { <td>{{ row.isTrial ? 'Deneme' : '–' }}</td> }
                    </tr>
                  }</tbody>
                </table>
              </div>
            }
          }
          @if (csvPreview()?.readyCount && assignableGroups().length) {
            <label class="field">Grubu boş satırları bu gruba koy (isteğe bağlı)<select [(ngModel)]="csvGroupId">
              <option value="">Gruba koyma, sonra kartından eklerim</option>@for (group of assignableGroups(); track group.id) { <option [value]="group.id">{{ group.courseName }}, {{ group.name }}</option> }</select>
              <span class="hint">{{ state.isOwner()
                ? 'Zaten kayıtlı olup atlanan öğrenciler bu gruba eklenmez; onları listeden seçip ekleyebilirsiniz.'
                : 'Zaten kayıtlı olup atlanan öğrenciler bu gruba eklenmez. Grubu boş kalan yeni öğrenciler sizin birebir öğrenciniz olur.' }}</span></label>
          }
          @if (cardError()) { <p class="alert" role="alert">{{ cardError() }}</p> }
          <div class="dialog-actions">
            <button type="button" class="btn-secondary" (click)="csvOpen.set(false)">Vazgeç</button>
            <button type="button" class="btn" (click)="commitCsv()" [disabled]="!csvPreview()?.readyCount || !!csvPreview()?.invalidCount || busy()">Öğrencileri ekle</button>
          </div>
        </section>
      </div>
    }
  `
})
export class StudentsSectionComponent {
  readonly state = inject(CoursePanelState);
  private readonly api = inject(CoursePanelApi);
  private readonly confirm = inject(PanelConfirm);
  private readonly auth = inject(StaffAuthService);
  /** Moving students from maxkoç or Master Hızlı Okuma (from the earlier screen, 21.11.2026): only where the owner manages one. */
  readonly importOpen = signal(false);
  readonly canImportFromProducts = computed(() => this.state.isOwner() && legacySources(this.auth.products()).length > 0);
  private readonly service = inject(CourseManagementService);
  readonly relationships = RELATIONSHIPS;
  readonly page = signal<PanelStudentPage | null>(null);
  readonly error = signal('');
  readonly notice = signal('');
  readonly busy = signal(false);
  readonly cardError = signal('');
  readonly editing = signal<{
    id: string; displayName: string; email: string; phoneNumber: string; isActive: boolean; emailsMuted: boolean;
    createdByMe: boolean; groups: string; groupIds: string[]; groupId: string; oneToOneTeacherUserId: string;
    birthDate: string; isTrial: boolean;
  } | null>(null);
  readonly guardians = signal<StudentGuardianLink[]>([]);
  readonly emails = signal<PanelSentEmail[]>([]);
  readonly account = signal<CourseStudentAccount | null>(null);
  readonly csvOpen = signal(false);
  readonly csvPreview = signal<StudentCsvImportPreview | null>(null);
  readonly csvName = signal('');
  readonly readyRows = computed(() => (this.csvPreview()?.rows ?? []).filter(row => row.status === 'Ready').slice(0, 50));
  readonly invalidRows = computed(() => (this.csvPreview()?.rows ?? []).filter(row => row.status === 'Invalid').slice(0, 20));
  readonly previewColumns = computed(() => studentImportPreviewColumns(this.readyRows()));
  /** Groups this user may place new or imported students into: all active groups for the owner, own groups for a teacher. */
  readonly assignableGroups = computed(() => groupsForStudentPlacement(
    this.state.groups(), this.state.isOwner(), this.state.myUserId() || this.auth.getCurrentUserId() || ''));
  readonly formatGuardian = formatImportGuardian;
  readonly age = ageOf;
  readonly birthDate = formatBirthDate;
  private csvText = '';
  readonly excelAccept = EXCEL_ACCEPT;

  /** The student list template: student contact plus optional group, teacher and guardian columns. */
  studentTemplate(): void { saveXlsx(STUDENT_TEMPLATE, 'ogrenci-listesi-sablonu.xlsx', 'Öğrenciler'); }
  filter: Required<Pick<PanelStudentFilter, 'q' | 'courseId' | 'groupId' | 'teacherId' | 'status' | 'sort' | 'skip' | 'take'>> = {
    q: '', courseId: '', groupId: '', teacherId: '', status: 'active', sort: 'name', skip: 0, take: 25
  };
  overdueChoice: '' | 'yes' | 'no' = '';
  enrollGroupId = '';
  /** 23.11.2026: students picked on the list (active ones on the current page), a group for them, a group for a CSV file. */
  readonly selected = signal<string[]>([]);
  readonly canPick = computed(() => this.state.isOwner() && !this.state.readOnly() && this.state.groups().length > 0);
  readonly movingFrom = signal('');
  bulkGroupId = '';
  moveGroupId = '';
  csvGroupId = '';
  guardian = { displayName: '', email: '', phoneNumber: '', relationship: 2 };

  groupsForCourse() {
    return this.filter.courseId ? this.state.groups().filter(group => group.courseId === this.filter.courseId) : this.state.groups();
  }

  constructor() {
    const query = readHashQuery();
    this.filter.q = query.get('q') ?? '';
    this.filter.courseId = query.get('kurs') ?? '';
    this.filter.groupId = query.get('grup') ?? '';
    this.filter.teacherId = query.get('ogretmen') ?? '';
    const statusParam = query.get('durum');
    this.filter.status = statusParam === 'archived' || statusParam === 'trial' || statusParam === 'all' ? statusParam : 'active';
    this.filter.sort = (query.get('sira') as PanelStudentFilter['sort'] & string) ?? 'name';
    this.filter.skip = Number(query.get('bas') ?? 0) || 0;
    this.filter.take = [25, 50, 100].includes(Number(query.get('adet'))) ? Number(query.get('adet')) : 25;
    this.overdueChoice = (query.get('borc') as 'yes' | 'no') ?? '';
    effect(() => { this.state.id(); this.state.version(); untracked(() => void this.load()); });
  }

  hasFilters(): boolean {
    return !!(this.filter.q || this.filter.courseId || this.filter.groupId || this.filter.teacherId || this.overdueChoice || this.filter.status !== 'active');
  }

  /** Students with an overdue payment, for the note above the list (owner only; one small request). */
  readonly overdueTotal = signal(0);
  private async loadOverdueTotal(id: string): Promise<void> {
    if (!this.state.isOwner()) { this.overdueTotal.set(0); return; }
    try { this.overdueTotal.set((await this.api.searchStudents(id, { status: 'active', overdue: true, skip: 0, take: 1 })).total ?? 0); }
    catch { this.overdueTotal.set(0); }
  }
  initials(name: string): string {
    const parts = name.replace(/^TEST\s+/i, '').trim().split(/\s+/).filter(Boolean);
    return ((parts[0]?.[0] ?? '') + (parts.length > 1 ? parts[parts.length - 1][0] : '')).toLocaleUpperCase('tr-TR');
  }
  /** One of four soft colours, always the same for the same name. */
  tone(name: string): string {
    let sum = 0;
    for (const char of name) sum = (sum + char.charCodeAt(0)) % 997;
    return ['c0', 'c1', 'c2', 'c3'][sum % 4];
  }

  async load(): Promise<void> {
    const id = this.state.id();
    if (!id) return;
    void this.loadOverdueTotal(id);
    writeHashQuery('ogrenciler', { q: this.filter.q, kurs: this.filter.courseId, grup: this.filter.groupId, ogretmen: this.filter.teacherId,
      durum: this.filter.status === 'active' ? null : this.filter.status, sira: this.filter.sort === 'name' ? null : this.filter.sort,
      bas: this.filter.skip || null, adet: this.filter.take === 25 ? null : this.filter.take, borc: this.overdueChoice });
    this.error.set('');
    try {
      this.page.set(await this.api.searchStudents(id, { ...this.filter, overdue: this.overdueChoice === '' ? null : this.overdueChoice === 'yes' }));
    } catch (error) { this.error.set(problemText(error, 'Öğrenciler yüklenemedi.')); }
  }

  search(): void { this.filter.skip = 0; void this.load(); }
  clear(): void {
    this.filter = { ...this.filter, q: '', courseId: '', groupId: '', teacherId: '', status: 'active', skip: 0 };
    this.overdueChoice = '';
    void this.load();
  }
  move(direction: number): void { this.filter.skip = Math.max(0, this.filter.skip + direction * this.filter.take); void this.load(); }
  toggleSort(field: 'name' | 'created'): void {
    this.filter.sort = this.filter.sort === field ? `-${field}` as PanelStudentFilter['sort'] & string : field;
    this.search();
  }
  sortMark(field: string): string { return this.filter.sort === field ? '↑' : this.filter.sort === `-${field}` ? '↓' : ''; }
  groupNames(student: PanelStudentRow): string {
    const groups = student.groups.map(group => group.name);
    // Live test 21.11.2026: a one-to-one student showed only "–".
    if (student.oneToOneTeacherUserId)
      groups.push(this.state.isOwner() ? `Birebir: ${this.state.teacherName(student.oneToOneTeacherUserId).replace(/ \(.*\)$/, '')}` : 'Birebir');
    return groups.join(', ') || '–';
  }
  money(value: number): string { return formatMoney(value); }
  date(value: string): string { return formatDate(value); }
  dateTime(value: string): string { return formatDateTime(value); }
  relationLabel(value: string): string {
    return ({ Mother: 'annesi', Father: 'babası', LegalGuardian: 'yasal vasisi', Parent: 'velisi', Other: 'yakını' } as Record<string, string>)[value] ?? 'velisi';
  }

  canEditContact(form: { id: string; createdByMe: boolean }): boolean {
    return this.state.isOwner() || !form.id || form.createdByMe;
  }

  canConvertTrial(student: Pick<PanelStudentRow, 'createdByMe'>): boolean {
    return !this.state.readOnly() && (this.state.isOwner() || !!student.createdByMe);
  }

  openNew(): void {
    this.cardError.set('');
    this.editing.set({
      id: '', displayName: '', email: '', phoneNumber: '', isActive: true, emailsMuted: false,
      createdByMe: true, groups: '', groupIds: [], groupId: '', oneToOneTeacherUserId: '',
      birthDate: '', isTrial: false
    });
  }

  async openCard(student: PanelStudentRow): Promise<void> {
    this.cardError.set('');
    this.guardians.set([]); this.emails.set([]); this.account.set(null);
    this.editing.set({
      id: student.id, displayName: student.displayName, email: student.email ?? '', phoneNumber: student.phoneNumber ?? '',
      isActive: student.isActive, emailsMuted: student.emailsMuted, createdByMe: !!student.createdByMe,
      groups: student.groups.map(group => `${group.courseName}, ${group.name}`).join('; '), groupIds: student.groups.map(group => group.id),
      groupId: '', oneToOneTeacherUserId: student.oneToOneTeacherUserId ?? '',
      birthDate: student.birthDate ?? '', isTrial: !!student.isTrial
    });
    const id = this.state.id();
    if (!this.state.isOwner()) {
      if (student.createdByMe) {
        const guardians = await this.service.getStudentGuardians(id, student.id).catch(() => []);
        if (this.editing()?.id === student.id) this.guardians.set(guardians);
      }
      return;
    }
    const [guardians, emails, account] = await Promise.all([
      this.service.getStudentGuardians(id, student.id).catch(() => []),
      this.api.sentEmails(id, 0, 1, student.id).catch(() => []),
      this.service.getStudentAccount(id, student.id).catch(() => null)
    ]);
    if (this.editing()?.id !== student.id) return;
    this.guardians.set(guardians); this.emails.set(emails); this.account.set(account);
  }

  /** The student's statement as a readable Turkish Excel workbook. */
  statementCsv(account: CourseStudentAccount): void {
    const student = this.editing();
    if (!student?.id) return;
    const rows = courseStudentStatementRows(student.displayName, account)
      .map(row => row.map(cell => cell === null ? '' : String(cell)));
    const slug = foldTurkishFileName(student.displayName) || student.id;
    saveXlsx(rows, `ogrenci-ekstresi-${slug}.xlsx`, 'Ekstre');
  }

  /** The student's statement as a server-rendered PDF. */
  async statementPdf(account: CourseStudentAccount): Promise<void> {
    const student = this.editing();
    if (!student?.id) return;
    this.busy.set(true); this.cardError.set('');
    try {
      const slug = foldTurkishFileName(student.displayName) || 'ogrenci';
      const fileName = `ogrenci-ekstresi-${slug}.pdf`;
      const doc = courseStudentStatementPdf(student.displayName, account);
      const blob = await this.api.downloadPdf(this.state.id(), { ...doc, fileName });
      saveBlob(blob, fileName);
    } catch (error) { this.cardError.set(await problemTextAsync(error, 'PDF hazırlanamadı.')); }
    finally { this.busy.set(false); }
  }

  closeCard(): void { this.editing.set(null); this.enrollGroupId = ''; this.guardian = { displayName: '', email: '', phoneNumber: '', relationship: 2 }; }

  private async act(work: () => Promise<void>, done: string): Promise<void> {
    this.busy.set(true);
    this.cardError.set('');
    try { await work(); if (done) this.notice.set(done); }
    catch (error) { this.cardError.set(problemText(error)); }
    finally { this.busy.set(false); }
  }

  async save(): Promise<void> {
    const form = this.editing();
    if (!form) return;
    const isNew = !form.id;
    const done = isNew
      ? (this.state.isOwner() ? 'Öğrenci eklendi. Kartından gruba ve veliye ekleyebilirsiniz.' : 'Öğrenci eklendi. Kartından veli ekleyebilirsiniz.')
      : 'Öğrenci bilgileri kaydedildi.';
    await this.act(async () => {
      if (form.id) await this.service.updateStudent(this.state.id(), form.id, form.displayName.trim(), form.email, form.phoneNumber, form.isActive,
        { birthDate: form.birthDate || null, isTrial: form.isTrial });
      else await this.service.addStudent(this.state.id(), form.displayName.trim(), form.email, form.phoneNumber,
        form.groupId || null, this.state.isOwner() ? (form.oneToOneTeacherUserId || null) : null,
        form.birthDate || null, form.isTrial);
      this.closeCard();
      await this.load();
      if (isNew && form.groupId) await this.state.refreshLists();
    }, done);
  }

  /** 15.12.2026: turns a trial student into an enrolled student while keeping their stored birthDate. */
  async convertTrial(student: Pick<PanelStudentRow, 'id' | 'displayName' | 'email' | 'phoneNumber' | 'isActive'>): Promise<void> {
    this.busy.set(true);
    this.error.set('');
    this.cardError.set('');
    try {
      await this.service.updateStudent(this.state.id(), student.id, student.displayName.trim(),
        student.email ?? '', student.phoneNumber ?? '', student.isActive, { isTrial: false });
      if (this.editing()?.id === student.id) this.closeCard();
      this.notice.set('Öğrenci kayda çevrildi.');
      await this.load();
    } catch (error) {
      const message = problemText(error);
      if (this.editing()?.id === student.id) this.cardError.set(message);
      else this.error.set(message);
    } finally { this.busy.set(false); }
  }

  async archive(): Promise<void> {
    const form = this.editing();
    if (!form?.id) return;
    await this.act(async () => {
      await this.service.updateStudent(this.state.id(), form.id, form.displayName.trim(), form.email, form.phoneNumber, !form.isActive);
      this.closeCard();
      await this.load();
    }, form.isActive ? 'Öğrenci arşive kaldırıldı; grup kayıtları kapandı.' : 'Öğrenci yeniden etkinleştirildi. Gruplara yeniden ekleyebilirsiniz.');
  }

  /** Groups the student is not in yet (20.11.2026: the group the student was already in could be chosen again). */
  openGroups(current: string[]) { return this.state.groups().filter(group => !current.includes(group.id)); }

  async enroll(): Promise<void> {
    const form = this.editing();
    if (!form?.id || !this.enrollGroupId) return;
    let full = 0;
    await this.act(async () => {
      full = (await this.service.enrollStudent(this.state.id(), this.enrollGroupId, form.id))?.fullRoomLessons ?? 0;
      const group = this.state.groups().find(item => item.id === this.enrollGroupId);
      this.editing.set({ ...form, groups: [form.groups, group ? `${group.courseName}, ${group.name}` : ''].filter(Boolean).join('; '),
        groupIds: [...form.groupIds, this.enrollGroupId] });
      this.enrollGroupId = '';
      await this.load();
      // The group counts on Kurslar ve gruplar follow at once (live test 23.11.2026: they waited for a reload).
      await this.state.refreshLists();
    }, 'Öğrenci gruba eklendi.');
    if (full && !this.error()) this.notice.set('Öğrenci gruba eklendi.' + fullRoomNotice(full));
  }

  groupLabel(groupId: string, fallback: string): string {
    const group = this.state.groups().find(item => item.id === groupId);
    return group ? `${group.courseName}, ${group.name}` : fallback;
  }

  /** Takes the student out of a group: the enrollment is archived and their place in the group's future lessons is cancelled. */
  async leaveGroup(groupId: string): Promise<void> {
    const form = this.editing();
    if (!form?.id) return;
    const label = this.groupLabel(groupId, 'bu grup');
    if (!await this.confirm.ask(`${form.displayName} ${label} grubundan çıkarılsın mı? Grubun gelecek derslerinde artık yer almaz; geçmiş yoklama ve ödevler kalır.`,
      { title: 'Gruptan çıkar', confirmText: 'Gruptan çıkar', danger: true })) return;
    await this.act(async () => {
      await this.api.removeFromGroup(this.state.id(), groupId, form.id);
      this.editing.set({ ...form, groupIds: form.groupIds.filter(id => id !== groupId) });
      await this.load();
      // The group counts on Kurslar ve gruplar follow at once (live test 23.11.2026: they waited for a reload).
      await this.state.refreshLists();
    }, 'Öğrenci gruptan çıkarıldı.');
  }

  /** One step instead of "out, then in": the student leaves the old group's planned lessons and joins the new group's. */
  async moveGroup(fromGroupId: string): Promise<void> {
    const form = this.editing();
    const target = this.state.groups().find(item => item.id === this.moveGroupId);
    if (!form?.id || !target) return;
    let full = 0;
    await this.act(async () => {
      full = (await this.api.moveToGroup(this.state.id(), fromGroupId, form.id, target.id))?.fullRoomLessons ?? 0;
      this.editing.set({ ...form, groupIds: [...form.groupIds.filter(id => id !== fromGroupId), target.id] });
      this.movingFrom.set('');
      this.moveGroupId = '';
      await this.load();
      // The group counts on Kurslar ve gruplar follow at once (live test 23.11.2026: they waited for a reload).
      await this.state.refreshLists();
    }, `Öğrenci ${target.courseName}, ${target.name} grubuna taşındı.`);
    if (full && !this.cardError()) this.notice.set(`Öğrenci ${target.name} grubuna taşındı.` + fullRoomNotice(full));
  }

  isPicked(id: string): boolean { return this.selected().includes(id); }
  pick(id: string, on: boolean): void { this.selected.update(list => on ? [...new Set([...list, id])] : list.filter(item => item !== id)); }
  allPicked(rows: PanelStudentRow[]): boolean {
    const active = rows.filter(row => row.isActive);
    return active.length > 0 && active.every(row => this.isPicked(row.id));
  }
  pickAll(rows: PanelStudentRow[], on: boolean): void {
    const ids = rows.filter(row => row.isActive).map(row => row.id);
    this.selected.update(list => on ? [...new Set([...list, ...ids])] : list.filter(item => !ids.includes(item)));
  }

  /** The picked students join one group; those already in it are counted, not added twice. */
  async addSelectedToGroup(): Promise<void> {
    const group = this.state.groups().find(item => item.id === this.bulkGroupId);
    const ids = this.selected();
    if (!group || !ids.length) return;
    this.busy.set(true); this.error.set(''); this.notice.set('');
    try {
      const result = await this.api.addToGroup(this.state.id(), group.id, ids);
      this.selected.set([]);
      this.bulkGroupId = '';
      await this.state.refreshLists();
      await this.load();
      const already = result.alreadyInGroup ? ` ${result.alreadyInGroup} öğrenci zaten bu gruptaydı.` : '';
      this.notice.set(`${result.added} öğrenci ${group.courseName}, ${group.name} grubuna eklendi.${already}` + fullRoomNotice(result.fullRoomLessons));
    } catch (error) { this.error.set(problemText(error)); }
    finally { this.busy.set(false); }
  }

  async setSolo(teacherUserId: string): Promise<void> {
    const form = this.editing();
    if (!form?.id) return;
    await this.act(async () => {
      await this.api.setOneToOneTeacher(this.state.id(), form.id, teacherUserId || null);
      this.editing.set({ ...form, oneToOneTeacherUserId: teacherUserId });
      await this.load();
    }, teacherUserId ? 'Birebir öğretmeni kaydedildi.' : 'Birebir ders kaldırıldı.');
  }

  async addGuardian(): Promise<void> {
    const form = this.editing();
    if (!form?.id) return;
    await this.act(async () => {
      await this.service.linkGuardian(this.state.id(), form.id, crypto.randomUUID(), this.guardian.relationship,
        { displayName: this.guardian.displayName.trim(), email: this.guardian.email, phoneNumber: this.guardian.phoneNumber });
      this.guardians.set(await this.service.getStudentGuardians(this.state.id(), form.id));
      this.guardian = { displayName: '', email: '', phoneNumber: '', relationship: 2 };
    }, 'Veli eklendi.');
  }

  async unlink(guardian: StudentGuardianLink): Promise<void> {
    const form = this.editing();
    if (!form?.id) return;
    await this.act(async () => {
      await this.service.unlinkGuardian(this.state.id(), form.id, guardian.id);
      this.guardians.set(await this.service.getStudentGuardians(this.state.id(), form.id));
    }, 'Veli bağlantısı kaldırıldı.');
  }

  async mute(muted: boolean): Promise<void> {
    const form = this.editing();
    if (!form?.id) return;
    await this.act(async () => {
      await this.api.muteStudentEmails(this.state.id(), form.id, muted);
      this.editing.set({ ...form, emailsMuted: muted });
      await this.load();
    }, muted ? 'Bu öğrenci ve velilerine e-posta gönderilmeyecek.' : 'E-postalar yeniden açıldı.');
  }

  async pickCsv(event: Event): Promise<void> {
    const input = event.target as HTMLInputElement;
    const file = input.files?.[0];
    this.csvPreview.set(null);
    this.cardError.set('');
    this.csvName.set(file?.name ?? '');
    if (!file) return;
    if (file.size > 1_000_000) { this.cardError.set('Dosya en çok 1 MB olabilir.'); return; }
    // 07.12.2026: an Excel file (first sheet) is read here and sent as the text the service reads.
    try { this.csvText = await studentFileText(file); }
    catch (error) { this.cardError.set(error instanceof Error ? error.message : 'Dosya okunamadı.'); input.value = ''; return; }
    // The same file can be chosen again after it is fixed.
    input.value = '';
    try { this.csvPreview.set(await this.service.previewStudentCsv(this.state.id(), this.csvText)); }
    catch (error) { this.cardError.set(problemText(error, 'Dosya okunamadı. İlk satırda ad, e-posta, telefon başlıkları olmalı.')); }
  }

  async commitCsv(): Promise<void> {
    const preview = this.csvPreview();
    if (!preview) return;
    await this.act(async () => {
      const group = this.assignableGroups().find(item => item.id === this.csvGroupId);
      const result = await this.service.commitStudentCsv(this.state.id(), preview.previewId, this.csvText, group?.id ?? null);
      this.csvOpen.set(false);
      this.csvPreview.set(null);
      this.notice.set(studentImportCommitSummary(result));
      await this.load();
      if (result.joinedGroupCount) await this.state.refreshLists();
    }, '');
  }
}

export const STUDENT_TEMPLATE = [
  ['ad', 'e-posta', 'telefon', 'grup', 'öğretmen', 'veli adı', 'veli e-posta', 'veli telefonu', 'yakınlık', 'doğum tarihi', 'deneme'],
  ['Ayşe Yılmaz', 'ayse@ornek.com', '0532 111 22 33', '8-A', '', 'Fatma Yılmaz', 'fatma@ornek.com', '0532 999 88 77', 'anne', '14.03.2015', 'hayır']
];

export interface StudentImportPreviewColumns {
  group: boolean;
  teacher: boolean;
  guardian: boolean;
  birthDate: boolean;
  trial: boolean;
}

/** Optional preview columns are shown only when at least one ready row has a value for them. */
export function studentImportPreviewColumns(rows: readonly StudentCsvImportRow[]): StudentImportPreviewColumns {
  const ready = rows.filter(row => row.status === 'Ready');
  return {
    group: ready.some(row => !!row.groupName?.trim()),
    teacher: ready.some(row => !!row.teacherName?.trim()),
    guardian: ready.some(row => !!row.guardianName?.trim()),
    birthDate: ready.some(row => !!row.birthDate?.trim()),
    trial: ready.some(row => !!row.isTrial)
  };
}

/** Guardian cell in the bulk student import preview table. */
export function formatImportGuardian(row: Pick<StudentCsvImportRow, 'guardianName' | 'relationship'>): string {
  const name = row.guardianName?.trim();
  if (!name) return '–';
  const relationship = row.relationship?.trim();
  return relationship ? `${name} (${relationship})` : name;
}

/** Summary shown after a bulk Excel/CSV student import commits. */
export function studentImportCommitSummary(result: Pick<StudentCsvImportCommit, 'createdCount' | 'joinedGroupCount' | 'guardianLinkedCount'>): string {
  const parts = [`${result.createdCount} öğrenci eklendi`];
  if (result.joinedGroupCount) parts.push(`${result.joinedGroupCount} öğrenci gruba kondu`);
  if (result.guardianLinkedCount) parts.push(`${result.guardianLinkedCount} veli bağlandı`);
  return `${parts.join(', ')}.`;
}

/** Groups a staff member may place new or imported students into (owner: all active groups; teacher: own groups only). */
export function groupsForStudentPlacement<T extends { teacherUserId: string }>(groups: readonly T[], isOwner: boolean, currentUserId: string): T[] {
  if (isOwner) return [...groups];
  return currentUserId ? groups.filter(group => group.teacherUserId === currentUserId) : [];
}

/** A student list file as the text the service reads: an Excel workbook's first sheet, or a CSV (older files). */
export async function studentFileText(file: File): Promise<string> {
  const bytes = await blobBytes(file);
  return bytes[0] === 0x50 && bytes[1] === 0x4B ? spreadsheetAsCsvText(file) : readCsvText(bytes.buffer as ArrayBuffer);
}

/** Excel in Turkish saves CSV as Windows-1254, not UTF-8; read UTF-8 when the bytes are valid UTF-8. */
export function readCsvText(bytes: ArrayBuffer): string {
  try { return new TextDecoder('utf-8', { fatal: true }).decode(bytes); }
  catch { return new TextDecoder('windows-1254').decode(bytes); }
}
