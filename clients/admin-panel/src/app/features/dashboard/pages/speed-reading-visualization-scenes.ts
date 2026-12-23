import { spreadsheetAsCsvFile } from '../../../shared/spreadsheet';
import { CommonModule } from '@angular/common';
import { A11yModule } from '@angular/cdk/a11y';
import { Component, HostListener, OnInit, inject, signal, ChangeDetectionStrategy } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { MatIconModule } from '@angular/material/icon';
import { Observable, finalize } from 'rxjs';
import {
  SpeedReadingAdminService,
  SpeedReadingAgeGroup,
  SpeedReadingVisualizationExerciseOption,
  SpeedReadingVisualizationImportResult,
  SpeedReadingVisualizationPage,
  SpeedReadingVisualizationQuestionRequest,
  SpeedReadingVisualizationScene,
  SpeedReadingVisualizationSceneRequest
} from '../../../core/services/speed-reading-admin.service';
import { ToasterService } from '../../../core/services/toaster.service';

@Component({
  selector: 'app-speed-reading-visualization-scenes',
  standalone: true,
  imports: [CommonModule, FormsModule, A11yModule, MatIconModule],
  template: `
    <main class="space-y-6">
      <header class="flex flex-wrap items-end justify-between gap-3">
        <div><p class="text-sm font-medium text-(--ui-brand-text)">Hızlı Okuma servisi</p><h1 class="mt-1 text-2xl font-bold text-(--ui-text)">Görselleştirme sahneleri</h1><p class="mt-2 text-sm text-(--ui-text-muted)">Sahneleri, soruları ve CSV içe aktarma akışını yönetin.</p></div>
        <div class="actions"><label class="secondary upload">Excel içe aktar<input type="file" accept=".xlsx,application/vnd.openxmlformats-officedocument.spreadsheetml.sheet" (change)="onFileSelected($event)" /></label><button type="button" (click)="startSceneCreate()" class="primary">Yeni sahne</button></div>
      </header>

      @if (error()) { <div role="alert" class="rounded-lg border border-(--ui-danger-soft) bg-(--ui-danger-soft) p-4 text-sm text-(--ui-danger)">{{ error() }}</div> }
      @if (importResult()) { <div role="status" class="rounded-lg border border-(--ui-success-soft) bg-(--ui-success-soft) p-4 text-sm text-(--ui-success)"><p>{{ importResult()!.message }} <span class="muted">Başarılı: {{ importResult()!.successCount }}, başarısız: {{ importResult()!.failedCount }}</span></p>@if (importResult()!.errors.length) {<ul class="import-errors"><li *ngFor="let item of importResult()!.errors">{{ item }}</li></ul>}</div> }

      @if (sceneEditing()) {
        <div class="dialog-backdrop" role="presentation" (click)="cancelSceneEdit()">
        <form (ngSubmit)="saveScene()" class="dialog-panel" role="dialog" aria-modal="true" aria-labelledby="scene-dialog-title" cdkTrapFocus [cdkTrapFocusAutoCapture]="true" (click)="$event.stopPropagation()">
          <div class="dialog-header"><div><p class="dialog-eyebrow">Görselleştirme sahnesi</p><h2 id="scene-dialog-title">{{ sceneEditingId ? 'Sahneyi ve soruları düzenle' : 'Yeni sahne ve sorular' }}</h2></div><button type="button" (click)="cancelSceneEdit()" class="icon-button" aria-label="Dialogu kapat"><mat-icon>close</mat-icon></button></div>
          <div class="dialog-body">
          <div class="form-grid"><label class="wide">Sahne açıklaması<textarea [(ngModel)]="sceneDraft.description" name="sceneDescription" required minlength="10" maxlength="10000"></textarea></label><label>Egzersiz<select [(ngModel)]="sceneDraft.exerciseId" name="sceneExercise" required><option value="">Seçin</option>@for (exercise of exercises(); track exercise.id) {<option [value]="exercise.id">{{ exercise.title }} — Seviye {{ exercise.difficultyLevel }}</option>}</select></label><label>Görsel URL<input [(ngModel)]="sceneDraft.imageUrl" name="sceneImageUrl" maxlength="2000" /></label><label>Süre (saniye)<input type="number" [(ngModel)]="sceneDraft.duration" name="sceneDuration" min="5" max="120" required /></label><label>Zorluk<input type="number" [(ngModel)]="sceneDraft.difficultyLevel" name="sceneDifficulty" min="1" max="5" required /></label><label>Görüntüleme sırası<input type="number" [(ngModel)]="sceneDraft.displayOrder" name="sceneOrder" min="1" max="10000" required /></label><label>Çalışma modu<select [(ngModel)]="sceneDraft.mode" name="sceneMode"><option value="practice">Alıştırma</option><option value="assessment">Ölçme</option></select><span class="hint">Ölçme modunda en az bir soru gerekir; alıştırma modunda soru isteğe bağlıdır.</span></label><label>Hedef yaş grubu<select [(ngModel)]="sceneDraft.targetAgeGroupConfigurationId" name="sceneAgeGroup"><option [ngValue]="null">Tüm yaş grupları</option>@for (group of ageGroups(); track group.id) {<option [ngValue]="group.id">{{ group.displayName }} ({{ group.minAge }}–{{ group.maxAge }} yaş)</option>}</select></label></div>
          <section class="question-section"><div class="flex items-center justify-between gap-3"><div><h3 class="font-semibold text-(--ui-text)">Sorular</h3><p class="muted">Sahne sonunda kullanıcıya sorulacak hatırlama soruları.</p></div><button type="button" (click)="addQuestion()" class="secondary">Soru ekle</button></div>@for (question of sceneDraft.questions; track $index; let index = $index) {<article class="question-card"><div class="flex items-center justify-between gap-3"><strong>{{ index + 1 }}. soru</strong><button type="button" (click)="removeQuestion(index)" class="danger">Sil</button></div><label>Soru metni<input [(ngModel)]="question.questionText" [name]="'questionText' + index" required maxlength="1000" /></label><div class="form-grid">@for (option of question.options; track $index; let optionIndex = $index) {<label>Şık {{ optionIndex + 1 }}<input [(ngModel)]="question.options[optionIndex]" [name]="'questionOption' + index + '-' + optionIndex" required maxlength="500" /></label>}<label>Doğru cevap<select [(ngModel)]="question.correctAnswer" [name]="'questionCorrect' + index" required><option value="">Seçin</option>@for (option of question.options; track $index; let optionIndex = $index) {<option [value]="option">{{ option || 'Şık ' + (optionIndex + 1) }}</option>}</select></label><label>Soru tipi<input [(ngModel)]="question.questionType" [name]="'questionType' + index" required maxlength="80" /></label><label class="wide">İpucu<textarea [(ngModel)]="question.hintText" [name]="'questionHint' + index" maxlength="500"></textarea></label></div></article>} @empty {<p class="empty">Bu sahne için henüz soru eklenmedi.</p>}</section>
          </div><div class="dialog-footer"><button type="button" (click)="cancelSceneEdit()" class="secondary">İptal</button><button type="submit" class="primary" [disabled]="saving()">Kaydet</button></div>
        </form></div>
      }

      <section class="data-card space-y-4"><form (ngSubmit)="loadScenes()" class="inline-filter"><input [(ngModel)]="searchTerm" name="sceneSearch" placeholder="Açıklamada ara" maxlength="100" /><select [(ngModel)]="difficultyLevel" name="sceneDifficultyFilter"><option [ngValue]="undefined">Tüm seviyeler</option><option [ngValue]="1">Seviye 1</option><option [ngValue]="2">Seviye 2</option><option [ngValue]="3">Seviye 3</option><option [ngValue]="4">Seviye 4</option><option [ngValue]="5">Seviye 5</option></select><button type="submit" class="secondary">Filtrele</button></form><div class="overflow-x-auto"><table class="data-table"><thead><tr><th>Açıklama</th><th>Egzersiz</th><th>Seviye</th><th>Süre</th><th>Mod</th><th>Soru</th><th></th></tr></thead><tbody>@for (scene of scenes().items; track scene.id) {<tr><td>{{ scene.description | slice:0:100 }}{{ scene.description.length > 100 ? '…' : '' }}</td><td>{{ exerciseTitle(scene.exerciseId) }}</td><td>{{ scene.difficultyLevel }}</td><td>{{ scene.duration }} sn</td><td>{{ scene.mode === 'practice' ? 'Alıştırma' : 'Ölçme' }}</td><td>{{ scene.questions.length }}</td><td class="actions"><button type="button" (click)="startSceneEdit(scene)">Düzenle</button><button type="button" (click)="deleteScene(scene)" class="danger">Sil</button></td></tr>} @empty {<tr><td colspan="7" class="empty">Sahne bulunamadı.</td></tr>}</tbody></table></div><div class="pager"><span>Toplam {{ scenes().totalCount }}</span><button type="button" (click)="changePage(pageNumber - 1)" [disabled]="pageNumber <= 1 || loading()">Önceki</button><button type="button" (click)="changePage(pageNumber + 1)" [disabled]="pageNumber >= totalPages() || loading()">Sonraki</button></div></section>
    </main>
  `,
  changeDetection: ChangeDetectionStrategy.Eager,
  styles: [`
    :host { display: block; }
    .muted { color: var(--ui-text-muted); font-size: .85rem; }
    .data-card, .form-card { border: 1px solid var(--ui-border); border-radius: .75rem; padding: 1rem; background: var(--ui-surface); }
    .form-card { display: grid; gap: 1rem; }
    .form-grid { display: grid; gap: 1rem; grid-template-columns: repeat(auto-fit, minmax(12rem, 1fr)); }
    label { display: grid; gap: .35rem; font-size: .875rem; font-weight: 500; color: var(--ui-text); }
    input, textarea, select { width: 100%; border: 1px solid var(--ui-border-strong); border-radius: .5rem; padding: .55rem .7rem; background: transparent; font: inherit; color: inherit; }
    textarea { min-height: 5rem; resize: vertical; }
    .wide { grid-column: 1 / -1; }
    .primary, .secondary, .danger { border-radius: .5rem; padding: .55rem .8rem; font-size: .875rem; font-weight: 600; }
    .primary { background: var(--ui-brand); color: var(--ui-brand-contrast); }
    .secondary { border: 1px solid var(--ui-border-strong); }
    .danger { color: var(--ui-danger); }
    .actions, .inline-filter, .form-actions, .pager { display: flex; flex-wrap: wrap; align-items: center; gap: .5rem; }
    .form-actions { justify-content: flex-end; }
    .inline-filter input { flex: 1 1 16rem; }
    .pager { justify-content: flex-end; }
    .question-section { display: grid; gap: .75rem; border-top: 1px solid var(--ui-border); padding-top: 1rem; }
    .question-card { display: grid; gap: .75rem; border: 1px solid var(--ui-border); border-radius: .6rem; padding: .8rem; }
    .empty { color: var(--ui-text-muted); padding: 1.25rem; text-align: center; }
    .upload { cursor: pointer; } .upload input { display: none; }
    .import-errors { max-height: 10rem; overflow: auto; margin-top: .5rem; padding-left: 1.25rem; }
    .dialog-backdrop { position: fixed; inset: 0; z-index: 1000; display: grid; place-items: center; padding: 1rem; background: color-mix(in srgb, var(--ui-text) 68%, transparent); backdrop-filter: blur(4px); }
    .dialog-panel { display: flex; width: min(76rem, 100%); height: min(52rem, calc(100vh - 2rem)); flex-direction: column; overflow: hidden; border: 1px solid var(--ui-border); border-radius: 1rem; background: var(--ui-surface); color: var(--ui-text); box-shadow: 0 24px 70px color-mix(in srgb, var(--ui-text) 28%, transparent); }
    .dialog-header, .dialog-footer { display: flex; align-items: center; justify-content: space-between; gap: 1rem; padding: 1rem 1.25rem; border-color: var(--ui-border); }
    .dialog-header { border-bottom-width: 1px; } .dialog-footer { justify-content: flex-end; border-top-width: 1px; }
    .dialog-header h2 { font-size: 1.15rem; font-weight: 700; } .dialog-eyebrow { color: var(--ui-brand); font-size: .7rem; font-weight: 800; letter-spacing: 0; }
    .dialog-body { display: grid; gap: 1rem; overflow: auto; padding: 1.25rem; }
    .icon-button { display: inline-grid; height: 2.25rem; width: 2.25rem; place-items: center; border-radius: 999px; color: var(--ui-text-muted); }
    @media (max-width: 640px) { .dialog-backdrop { padding: .5rem; } .dialog-panel { height: calc(100vh - 1rem); } .form-grid { grid-template-columns: 1fr; } .wide { grid-column: auto; } }
  `]
})
export class SpeedReadingVisualizationScenesComponent implements OnInit {
  private readonly service = inject(SpeedReadingAdminService);
  private readonly toaster = inject(ToasterService);

  readonly scenes = signal<SpeedReadingVisualizationPage>({ items: [], totalCount: 0, pageNumber: 1, pageSize: 25 });
  readonly exercises = signal<SpeedReadingVisualizationExerciseOption[]>([]);
  readonly ageGroups = signal<SpeedReadingAgeGroup[]>([]);
  readonly sceneEditing = signal(false);
  readonly loading = signal(false);
  readonly saving = signal(false);
  readonly error = signal('');
  readonly importResult = signal<SpeedReadingVisualizationImportResult | null>(null);

  pageNumber = 1;
  readonly pageSize = 25;
  difficultyLevel: number | undefined;
  searchTerm = '';
  sceneEditingId: string | null = null;
  selectedFile: File | null = null;
  sceneDraft: SpeedReadingVisualizationSceneRequest = this.emptyScene();

  ngOnInit(): void {
    this.loadExercises();
    this.loadScenes();
    this.loadAgeGroups();
  }

  @HostListener('document:keydown.escape')
  closeDialogOnEscape(): void { if (this.sceneEditing()) this.cancelSceneEdit(); }

  loadScenes(): void {
    this.loading.set(true);
    this.service.getVisualizationScenes(this.pageNumber, this.pageSize, this.difficultyLevel, this.searchTerm)
      .pipe(finalize(() => this.loading.set(false)))
      .subscribe({
        next: value => this.scenes.set(value),
        error: () => this.error.set('Görselleştirme sahneleri yüklenemedi. Sayfayı yenileyip yeniden deneyin.')
      });
  }

  loadExercises(): void {
    this.service.getVisualizationExercises().subscribe({
      next: value => this.exercises.set(value),
      error: () => this.error.set('Görselleştirme egzersizleri yüklenemedi. Sayfayı yenileyip yeniden deneyin.')
    });
  }

  loadAgeGroups(): void {
    this.service.getActiveAgeGroups().subscribe({
      next: value => this.ageGroups.set(value),
      error: () => this.error.set('Yaş grupları yüklenemedi. Sayfayı yenileyip yeniden deneyin.')
    });
  }

  startSceneCreate(): void {
    this.sceneEditingId = null;
    this.sceneDraft = this.emptyScene();
    this.sceneEditing.set(true);
    this.error.set('');
  }

  startSceneEdit(scene: SpeedReadingVisualizationScene): void {
    this.loading.set(true);
    this.service.getVisualizationScene(scene.id).pipe(finalize(() => this.loading.set(false))).subscribe({
      next: value => {
        this.sceneEditingId = value.id;
        this.sceneDraft = this.toRequest(value);
        this.sceneEditing.set(true);
      },
      error: () => this.error.set('Sahne ayrıntıları yüklenemedi. Sayfayı yenileyip yeniden deneyin.')
    });
  }

  cancelSceneEdit(): void {
    this.sceneEditing.set(false);
    this.sceneEditingId = null;
  }

  addQuestion(): void {
    this.sceneDraft.questions = [...this.sceneDraft.questions, this.emptyQuestion(this.sceneDraft.questions.length + 1)];
  }

  removeQuestion(index: number): void {
    this.sceneDraft.questions = this.sceneDraft.questions.filter((_, itemIndex) => itemIndex !== index).map((question, itemIndex) => ({ ...question, displayOrder: itemIndex + 1 }));
  }

  saveScene(): void {
    if (!this.sceneDraft.exerciseId || !this.sceneDraft.description.trim()) return;
    this.saving.set(true);
    const request: Observable<unknown> = this.sceneEditingId
      ? this.service.updateVisualizationScene(this.sceneEditingId, this.sceneDraft)
      : this.service.createVisualizationScene(this.sceneDraft);
    request.pipe(finalize(() => this.saving.set(false))).subscribe({
      next: () => { this.cancelSceneEdit(); this.loadScenes(); },
      error: () => this.error.set('Görselleştirme sahnesi kaydedilemedi.')
    });
  }

  async deleteScene(scene: SpeedReadingVisualizationScene): Promise<void> {
    if (!await this.toaster.confirm('Bu görselleştirme sahnesi silinsin mi?', { title: 'Görselleştirme sahnesini sil' })) return;
    this.service.deleteVisualizationScene(scene.id).subscribe({
      next: () => this.loadScenes(),
      error: () => this.error.set('Görselleştirme sahnesi silinemedi.')
    });
  }

  async onFileSelected(event: Event): Promise<void> {
    const input = event.target as HTMLInputElement;
    const picked = input.files?.[0] ?? null;
    input.value = '';
    if (!picked) return;
    this.saving.set(true);
    this.importResult.set(null);
    // 07.12.2026: the service reads CSV line by line; the Excel file is converted in the browser.
    try { this.selectedFile = await spreadsheetAsCsvFile(picked, ',', true); }
    catch { this.saving.set(false); this.error.set('Excel dosyası okunamadı.'); return; }
    this.service.importVisualizationCsv(this.selectedFile).pipe(finalize(() => this.saving.set(false))).subscribe({
      next: value => { this.importResult.set(value); this.loadScenes(); },
      error: () => this.error.set('Excel içe aktarma başarısız oldu.')
    });
  }

  changePage(page: number): void {
    if (page < 1 || page > this.totalPages()) return;
    this.pageNumber = page;
    this.loadScenes();
  }

  totalPages(): number {
    return Math.max(1, Math.ceil(this.scenes().totalCount / this.pageSize));
  }

  exerciseTitle(exerciseId: string): string {
    return this.exercises().find(exercise => exercise.id === exerciseId)?.title ?? exerciseId;
  }

  private emptyScene(): SpeedReadingVisualizationSceneRequest {
    return { exerciseId: '', description: '', imageUrl: '', duration: 30, displayOrder: 1, difficultyLevel: 1, questions: [], targetAgeGroupConfigurationId: null, mode: 'practice' };
  }

  private emptyQuestion(displayOrder: number): SpeedReadingVisualizationQuestionRequest {
    return { questionText: '', options: ['', '', '', ''], correctAnswer: '', answerFormat: 'text', questionType: 'detail', displayOrder, hintText: '' };
  }

  private toRequest(scene: SpeedReadingVisualizationScene): SpeedReadingVisualizationSceneRequest {
    return {
      exerciseId: scene.exerciseId,
      description: scene.description,
      imageUrl: scene.imageUrl,
      duration: scene.duration,
      displayOrder: scene.displayOrder,
      difficultyLevel: scene.difficultyLevel,
      questions: scene.questions.map(question => ({ ...question, answerFormat: 'text' })),
      targetAgeGroupConfigurationId: scene.targetAgeGroupConfigurationId,
      mode: scene.mode ?? 'assessment'
    };
  }
}
