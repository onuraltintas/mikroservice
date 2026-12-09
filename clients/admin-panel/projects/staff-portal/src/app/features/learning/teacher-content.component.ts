import { HttpClient, HttpErrorResponse } from '@angular/common/http';
import { Component, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Observable } from 'rxjs';
import { environment } from '../../../environments/environment';
import { LEARNING_PANEL_STYLES } from './panel-styles';

interface LibrarySummary { library: { id: string; closedAt: string | null }; items: number; maxItems: number; bytes: number; maxBytes: number }
interface ItemRow { id: string; title: string; type: string; latestStatus: string; isRetired: boolean; publishedVersionNo: number | null; revision: number }
interface ItemPage { items: ItemRow[]; total: number }
interface LessonOption { id: string; name: string; grade: number | null; examCode: string | null }
interface LessonTree {
  lesson: LessonOption; units: { id: string; name: string }[]; topics: { id: string; unitId: string; name: string }[];
  outcomes: { id: string; code: string; name: string; topicIds: string[] }[];
}
interface Asset { id: string; mediaType: string; originalName: string }
type Doc = { type: 'doc'; content: unknown[] };

const STATUS: Record<string, string> = { Draft: 'Taslak', InReview: 'İncelemede', Approved: 'Onaylandı', Published: 'Yayında', Retired: 'Emekli' };
const TYPE: Record<string, string> = { Question: 'Soru', Lesson: 'Ders sayfası', Stimulus: 'Okuma metni', Video: 'Video', Document: 'Belge' };

/** Plain text and an optional picture as a rich-text document (the studio's format). */
export function textDoc(text: string, picture?: { assetId: string; alt: string } | null): Doc {
  const paragraphs = text.split(/\n{2,}/).map(part => part.trim()).filter(Boolean)
    .map(part => ({ type: 'paragraph', content: [{ type: 'text', text: part }] }));
  return { type: 'doc', content: [...paragraphs, ...(picture ? [{ type: 'image', attrs: { assetId: picture.assetId, alt: picture.alt, width: 100 } }] : [])] };
}

/** One multiple-choice question in the content service's body format (one part, single answer). */
export function questionBody(stem: string, choices: string[], correct: number, picture?: { assetId: string; alt: string } | null) {
  return {
    stem: textDoc(stem, picture),
    parts: [{ id: 'a', points: 1, interaction: { type: 'single', correct: `c${correct}`,
      choices: choices.map((text, i) => ({ id: `c${i}`, content: textDoc(text) })) } }]
  };
}

/**
 * ADR-004 L4.2: İçeriklerim. A teacher writes multiple-choice questions in their own library, places them on a topic and an
 * outcome, publishes them without review (their students see them on the topic as "Öğretmeninden"), offers them to the
 * platform, and uploads pictures and PDF documents. Everything goes to /api/content/v1/teacher (only the teacher's library).
 */
@Component({
  selector: 'staff-teacher-content', standalone: true, imports: [FormsModule],
  template: `<section class="tc" aria-labelledby="tc-title">
    <h3 id="tc-title">İçeriklerim</h3>
    <p class="lp-muted">Yazdığınız sorular incelemeye gitmeden yayımlanır; yalnız sizin öğrencileriniz konu sayfasında "Öğretmeninden" bölümünde görür.
      Beğendiklerinizi platforma önerebilirsiniz; editörler inceleyip herkese açabilir.</p>
    @if (error()) { <p class="lp-alert" role="alert">{{ error() }}</p> }
    @if (message()) { <p class="lp-ok" role="status">{{ message() }}</p> }
    @if (summary(); as s) {
      <p data-testid="library-usage">{{ s.items }}/{{ s.maxItems }} içerik, {{ mb(s.bytes) }}/{{ mb(s.maxBytes) }} MB dosya
        @if (s.library.closedAt) { <strong>. maxöğren paketiniz bittiği için öğrencileriniz içeriklerinizi şu an görmüyor; 90 gün içinde paket alırsanız geri gelir.</strong> }</p>
    }

    <table class="lp-table"><thead><tr><th scope="col">İçerik</th><th scope="col">Tür</th><th scope="col">Durum</th><th scope="col"></th></tr></thead><tbody>
      @for (item of items(); track item.id) {
        <tr><td>{{ item.title }}</td><td>{{ typeName(item.type) }}</td><td>{{ statusName(state(item)) }}</td>
          <td class="lp-actions">
            @if (state(item) === 'Draft') { <button type="button" class="lp-primary" [disabled]="busy()" (click)="act(item, 'publish')">Yayımla</button> }
            @if (state(item) === 'Published') {
              <button type="button" [disabled]="busy()" (click)="act(item, 'suggest')">Platforma öner</button>
              <button type="button" [disabled]="busy()" (click)="act(item, 'retire')">Yayından kaldır</button>
            }
          </td></tr>
      } @empty { <tr><td colspan="4" class="lp-muted">Henüz içeriğiniz yok. Aşağıdan ilk sorunuzu yazın.</td></tr> }
    </tbody></table>

    <form class="lp-card tc-form" (ngSubmit)="create()" aria-labelledby="tc-new">
      <h4 id="tc-new">Yeni soru</h4>
      <div class="tc-row">
        <label>Ders<select name="lesson" required [ngModel]="lessonId()" (ngModelChange)="openLesson($event)">
          <option value="" disabled>Ders seçin</option>@for (l of lessons(); track l.id) { <option [value]="l.id">{{ lessonName(l) }}</option> }</select></label>
        <label>Konu<select name="topic" required [ngModel]="topicId()" (ngModelChange)="topicId.set($event); outcomeId = ''" [disabled]="!tree()">
          <option value="" disabled>Konu seçin</option>@for (t of tree()?.topics ?? []; track t.id) { <option [value]="t.id">{{ t.name }}</option> }</select></label>
        <label>Kazanım<select name="outcome" required [(ngModel)]="outcomeId" [disabled]="!topicId()">
          <option value="" disabled>Kazanım seçin</option>@for (o of outcomes(); track o.id) { <option [value]="o.id">{{ o.code }} {{ o.name }}</option> }</select></label>
        <label>Zorluk<select name="difficulty" [(ngModel)]="difficulty">
          @for (d of [1, 2, 3, 4, 5]; track d) { <option [ngValue]="d">{{ d }}{{ d === 1 ? ' (kolay)' : d === 5 ? ' (zor)' : '' }}</option> }</select></label>
      </div>
      <label>Başlık<input name="title" maxlength="200" required [(ngModel)]="title" placeholder="Örn. Kesirlerle toplama 1"></label>
      <label>Soru metni<textarea name="stem" rows="4" required [(ngModel)]="stem"></textarea></label>
      <div class="tc-row">
        <label>Görsel (isteğe bağlı)<input type="file" name="picture" accept="image/png,image/jpeg,image/gif,image/webp" (change)="upload($event)"></label>
        @if (picture()) { <label>Görselin açıklaması<input name="alt" maxlength="200" required [(ngModel)]="pictureAlt" placeholder="Görselde ne var?"></label> }
      </div>
      <fieldset><legend>Şıklar (doğru olanı işaretleyin)</legend>
        @for (c of choices; track $index; let i = $index) {
          <div class="tc-choice"><input type="radio" name="correct" [id]="'c' + i" [value]="i" [(ngModel)]="correct" [attr.aria-label]="'Şık ' + letter(i) + ' doğru'">
            <label [for]="'c' + i">{{ letter(i) }})</label><input [name]="'choice' + i" required [(ngModel)]="choices[i]" [attr.aria-label]="'Şık ' + letter(i)"></div>
        }
        <div class="lp-actions">
          @if (choices.length < 5) { <button type="button" (click)="choices.push('')">Şık ekle</button> }
          @if (choices.length > 2) { <button type="button" (click)="removeChoice()">Son şıkkı sil</button> }
        </div>
      </fieldset>
      <div class="lp-actions"><button type="submit" class="lp-primary" [disabled]="busy() || !ready()">Taslak olarak kaydet</button>
        <button type="button" [disabled]="busy() || !ready()" (click)="create(true)">Kaydet ve yayımla</button></div>
    </form>
  </section>`,
  styles: [LEARNING_PANEL_STYLES, `.tc{display:grid;gap:12px;margin-top:16px}.tc-form{display:grid;gap:10px}.tc-form label{display:grid;gap:4px}
    .tc-row{display:grid;gap:10px;grid-template-columns:repeat(auto-fit,minmax(180px,1fr))}
    .tc-choice{display:grid;grid-template-columns:auto auto 1fr;gap:8px;align-items:center;margin-bottom:6px}
    fieldset{border:1px solid var(--ds-line);border-radius:8px;padding:10px}`]
})
export class TeacherContentComponent {
  private readonly http = inject(HttpClient);
  private readonly root = `${environment.apiUrl}/content/v1/teacher`;
  readonly summary = signal<LibrarySummary | null>(null);
  readonly items = signal<ItemRow[]>([]);
  readonly lessons = signal<LessonOption[]>([]);
  readonly lessonId = signal('');
  readonly tree = signal<LessonTree | null>(null);
  readonly topicId = signal('');
  readonly picture = signal<Asset | null>(null);
  readonly busy = signal(false);
  readonly error = signal('');
  readonly message = signal('');
  readonly outcomes = computed(() => (this.tree()?.outcomes ?? []).filter(o => !this.topicId() || o.topicIds.includes(this.topicId())));
  title = ''; stem = ''; outcomeId = ''; difficulty = 3; correct = 0; pictureAlt = '';
  choices: string[] = ['', '', '', ''];

  constructor() {
    this.load();
    this.http.get<LessonOption[]>(`${this.root}/curriculum/lessons`).subscribe({ next: list => this.lessons.set(list), error: () => undefined });
  }

  typeName(type: string): string { return TYPE[type] ?? type; }
  state(item: ItemRow): string { return item.isRetired ? 'Retired' : item.latestStatus; }
  statusName(status: string): string { return STATUS[status] ?? status; }
  lessonName(l: LessonOption): string { return [l.examCode, l.grade ? `${l.grade}. sınıf` : null, l.name].filter(Boolean).join(', '); }
  letter(i: number): string { return 'ABCDE'[i]; }
  mb(bytes: number): string { return (bytes / 1024 / 1024).toLocaleString('tr-TR', { maximumFractionDigits: 1 }); }
  removeChoice(): void { this.choices.pop(); if (this.correct >= this.choices.length) this.correct = 0; }
  ready(): boolean {
    return !!this.title.trim() && !!this.stem.trim() && !!this.outcomeId && !!this.topicId() && this.choices.every(c => c.trim())
      && (!this.picture() || !!this.pictureAlt.trim());
  }

  openLesson(id: string): void {
    this.lessonId.set(id); this.topicId.set(''); this.outcomeId = ''; this.tree.set(null);
    this.http.get<LessonTree>(`${this.root}/curriculum/lessons/${id}/tree`).subscribe({ next: t => this.tree.set(t), error: e => this.error.set(problemText(e)) });
  }

  upload(event: Event): void {
    const file = (event.target as HTMLInputElement).files?.[0];
    if (!file) return;
    const form = new FormData(); form.append('file', file);
    this.run(this.http.post<Asset>(`${this.root}/assets`, form), asset => { this.picture.set(asset); this.message.set('Görsel yüklendi; bir açıklama yazın.'); this.load(); });
  }

  create(publish = false): void {
    const tree = this.tree(); const topic = tree?.topics.find(t => t.id === this.topicId());
    if (!tree || !topic) return;
    const picture = this.picture();
    const body = questionBody(this.stem.trim(), this.choices.map(c => c.trim()), this.correct, picture ? { assetId: picture.id, alt: this.pictureAlt.trim() } : null);
    const classification = {
      examCodes: tree.lesson.examCode ? [tree.lesson.examCode] : [], grade: tree.lesson.grade, lessonId: tree.lesson.id, unitId: topic.unitId, topicId: topic.id,
      outcomes: [{ nodeId: this.outcomeId, role: 'Primary' }], difficulty: this.difficulty, purpose: 'Practice', keywords: []
    };
    this.run(this.http.post<ItemRow>(`${this.root}/items`, { libraryId: '00000000-0000-0000-0000-000000000000', type: 'Question', title: this.title.trim(), schemaVersion: 1, body, classification }),
      created => {
        this.reset();
        if (publish) this.act(created, 'publish'); else { this.message.set('Taslak kaydedildi.'); this.load(); }
      });
  }

  act(item: ItemRow, action: 'publish' | 'suggest' | 'retire'): void {
    const done: Record<string, string> = { publish: 'Yayımlandı; öğrencileriniz konu sayfasında görür.', suggest: 'Platforma önerildi; editörler inceleyecek.', retire: 'Yayından kaldırıldı.' };
    this.run(this.http.post<ItemRow>(`${this.root}/items/${item.id}/actions/${action}`, { revision: item.revision }), () => { this.message.set(done[action]); this.load(); });
  }

  private reset(): void { this.title = ''; this.stem = ''; this.choices = ['', '', '', '']; this.correct = 0; this.picture.set(null); this.pictureAlt = ''; }

  private load(): void {
    this.http.get<LibrarySummary>(`${this.root}/library`).subscribe({ next: s => this.summary.set(s), error: e => this.error.set(problemText(e)) });
    this.http.get<ItemPage>(`${this.root}/items`).subscribe({ next: page => this.items.set(page.items), error: () => undefined });
  }

  private run<T>(request: Observable<T>, next: (value: T) => void): void {
    this.busy.set(true); this.error.set(''); this.message.set('');
    request.subscribe({ next: value => { this.busy.set(false); next(value); }, error: e => { this.busy.set(false); this.error.set(problemText(e)); } });
  }
}

/** The service's own Turkish message (body issues listed) or a sentence to act on. */
function problemText(error: unknown): string {
  if (error instanceof HttpErrorResponse) {
    const body = error.error as { message?: string; issues?: { message: string }[] } | null;
    if (body?.issues?.length) return `${body.message ?? 'Eksikler var'}: ${body.issues.map(issue => issue.message).join(' ')}`;
    if (body?.message) return body.message;
    if (error.status === 0) return 'Sunucuya ulaşılamadı. Bağlantınızı denetleyip yeniden deneyin.';
  }
  return 'İşlem tamamlanamadı. Biraz sonra yeniden deneyin.';
}
