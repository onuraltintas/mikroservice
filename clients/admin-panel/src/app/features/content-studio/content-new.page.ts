import { Component, DestroyRef, OnInit, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { BodyIssue, Classification, ContentLibrary, ContentStudioService, emptyClassification } from './content-studio.service';
import { ClassificationPickerComponent } from './classification-picker';
import { INTERACTIONS, newInteraction } from './interaction-editor';
import { newFormBody } from './assessment-editor';
import { newGameBody } from './game-editor';
import { STUDIO_STYLES, problemIssues, problemText } from './studio-ui';

/** A new, empty shared text (stimulus/1): read by several questions, with optional line numbers. */
export function newStimulusBody() { return { content: { type: 'doc', content: [] }, lineNumbers: false }; }

/** A new, empty question body of one answer type. */
export function newQuestionBody(type: string) {
  return { stem: { type: 'doc', content: [] }, parts: [{ id: 'p1', points: 1, interaction: newInteraction(type) }] };
}

/**
 * ADR-002 F1 (decision 07.12.2026): a new question starts with its place in the curriculum. The author chooses the library,
 * the answer type and the curriculum place; the question is then written in the editor.
 */
@Component({
  selector: 'app-content-new', standalone: true, imports: [FormsModule, RouterLink, ClassificationPickerComponent],
  template: `<section class="studio" aria-labelledby="new-title">
    <div class="row"><h2 id="new-title">{{ media ? mediaTitle[media] : form ? 'Yeni test ya da deneme' : stimulus ? 'Yeni ortak metin' : 'Yeni soru' }}</h2><span class="spacer"></span><a class="button" routerLink="/dashboard/icerik">Listeye dön</a></div>
    <p class="muted">@if (form) { Test ya da deneme, yayımlanmış sorulardan kurulur: bölümleri bir şablondan alabilir, soruları tek tek ya da havuzdan seçebilirsiniz. }
      @if (stimulus) { Ortak metin (bağlam), birden çok sorunun birlikte okuduğu metin, tablo ya da görseldir. Yayımlandıktan sonra sorulara bağlanır. }
      Önce müfredattaki yerini seçin; içeriği bir sonraki adımda yazacaksınız. Ders zorunludur, gerisini sonra da tamamlayabilirsiniz.</p>
    <form class="studio" (ngSubmit)="create()">
      <div class="card row">
        <label>Kütüphane<select name="library" required [(ngModel)]="libraryId"><option [ngValue]="null">Seçin</option>
          @for (l of libraries(); track l.id) { <option [ngValue]="l.id">{{ l.name }}</option> }</select></label>
        <label class="grow">Başlık (yalnız listede görünür)<input name="title" required maxlength="200" [(ngModel)]="title"></label>
        @if (!stimulus && !form && !media) { <label>Yanıt türü<select name="type" [(ngModel)]="type">
          @for (g of groups; track g) { <optgroup [label]="g">@for (i of byGroup(g); track i.type) { <option [value]="i.type">{{ i.label }}</option> }</optgroup> }
        </select></label> }
      </div>
      <app-classification-picker [value]="classification()" (changed)="classification.set($event)" />
      @if (error()) { <div role="alert"><p>{{ error() }}</p>
        @if (issues().length) { <ul class="issues">@for (i of issues(); track $index) { <li><code>{{ i.path }}</code> {{ i.message }}</li> }</ul> }</div> }
      <div class="row"><span class="spacer"></span>
        <button type="submit" class="primary" [disabled]="busy() || !libraryId || !title.trim() || !classification().lessonId">Oluştur ve yazmaya başla</button></div>
    </form>
  </section>`,
  styles: [STUDIO_STYLES + `.grow{flex:1;min-width:16rem}`]
})
export class ContentNewPage implements OnInit {
  private readonly studio = inject(ContentStudioService);
  private readonly router = inject(Router);
  private readonly destroy = inject(DestroyRef);
  readonly libraries = signal<ContentLibrary[]>([]);
  readonly classification = signal<Classification>(emptyClassification());
  readonly busy = signal(false);
  readonly error = signal('');
  readonly issues = signal<BodyIssue[]>([]);
  readonly groups = [...new Set(INTERACTIONS.map(x => x.group))];
  libraryId: string | null = null;
  title = '';
  type = 'single';
  private readonly kind = inject(ActivatedRoute).snapshot.queryParamMap.get('tur');
  readonly stimulus = this.kind === 'ortak-metin';
  readonly mediaTitle: Record<string, string> = { Video: 'Yeni video', Audio: 'Yeni ses / podcast', Document: 'Yeni PDF belge', Lesson: 'Yeni ders sayfası',
    Html5Activity: 'Yeni HTML5 etkinliği', H5P: 'Yeni H5P etkinliği', Game: 'Yeni oyun' };
  readonly form = this.kind === 'test';
  /** F3: media and lesson pages: tur=video, ses, belge, ders-sayfasi. */
  readonly media = ({ video: 'Video', ses: 'Audio', belge: 'Document', 'ders-sayfasi': 'Lesson', html5: 'Html5Activity', h5p: 'H5P', oyun: 'Game' } as Record<string, string>)[this.kind ?? ''] ?? null;

  ngOnInit() {
    this.studio.libraries().pipe(takeUntilDestroyed(this.destroy)).subscribe({
      next: list => { const active = list.filter(x => x.isActive); this.libraries.set(active); if (active.length === 1) this.libraryId = active[0].id; },
      error: e => this.error.set(problemText(e))
    });
  }

  byGroup(group: string) { return INTERACTIONS.filter(x => x.group === group); }

  create() {
    if (!this.libraryId || !this.title.trim()) return;
    this.busy.set(true); this.error.set(''); this.issues.set([]);
    this.studio.create({ libraryId: this.libraryId, type: this.media ?? (this.form ? 'AssessmentForm' : this.stimulus ? 'Stimulus' : 'Question'), title: this.title.trim(), schemaVersion: 1,
      body: this.media === 'Lesson' ? { blocks: [] } : this.media === 'Game' ? newGameBody() : this.media ? {} : this.form ? newFormBody() : this.stimulus ? newStimulusBody() : newQuestionBody(this.type),
      classification: this.classification() }).pipe(takeUntilDestroyed(this.destroy)).subscribe({
      next: item => this.router.navigate(['/dashboard/icerik', item.id]),
      error: e => { this.error.set(problemText(e)); this.issues.set(problemIssues(e)); this.busy.set(false); }
    });
  }
}
