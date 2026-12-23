import { HttpClient, HttpErrorResponse } from '@angular/common/http';
import { Component, computed, inject, signal, ChangeDetectionStrategy } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Observable, firstValueFrom } from 'rxjs';
import { environment } from '../../../environments/environment';
import { Debounce, PagerComponent } from './pager.component';
import { LEARNING_PANEL_STYLES } from './panel-styles';
import { TeacherAnswersComponent } from './teacher-answers.component';

interface LibrarySummary { library: { id: string; closedAt: string | null }; items: number; maxItems: number; bytes: number; maxBytes: number }
interface ItemRow { id: string; title: string; type: string; latestStatus: string; isRetired: boolean; publishedVersionNo: number | null; revision: number }
interface ItemPage { items: ItemRow[]; total: number; page: number; pageSize: number }
/** The item as the service returns it after a change or for editing. */
interface ItemDetail {
  id: string; type: string; title: string; revision: number; publishedVersionNo: number | null; isRetired: boolean;
  sourceKind: string; sourceUrl: string | null; license: string;
  working: { version: { status: string }; body: unknown };
  classification: { classification: { lessonId: string | null; topicId: string | null; difficulty: number | null; outcomes: { nodeId: string; role: string }[] } };
}
interface LessonOption { id: string; name: string; grade: number | null; examCode: string | null }
interface LessonTree {
  lesson: LessonOption; units: { id: string; name: string }[]; topics: { id: string; unitId: string; name: string }[];
  outcomes: { id: string; code: string; name: string; topicIds: string[] }[];
}
type Doc = { type: 'doc'; content: unknown[] };
export type Picture = { assetId: string; alt: string };
export type ContentKind = 'choice' | 'essay' | 'lesson';
/** What the form holds; also what an existing body is read back into. */
/** One part of a lesson page: a text, a picture, or a text with its picture under it. */
export interface Section { text: string; picture: Picture | null }
export interface ContentForm {
  kind: ContentKind; text: string; picture: Picture | null; choices: string[]; correct: number; maxWords: number | null; objectives: string;
  /** More than one choice is right: <c>corrects</c> holds them and <c>correct</c> is not used. */
  multiple: boolean; corrects: number[];
  /** A lesson page's parts, in reading order (questions use text and picture instead). */
  sections: Section[];
}
export const MAX_SECTIONS = 20;

const STATUS: Record<string, string> = { Draft: 'Taslak', InReview: 'İncelemede', Approved: 'Onaylandı', Published: 'Yayında', Retired: 'Yayından kaldırıldı' };
const TYPE: Record<string, string> = { Question: 'Soru', Lesson: 'Ders sayfası', Stimulus: 'Okuma metni', Video: 'Video', Document: 'Belge' };
const KIND: Record<ContentKind, string> = { choice: 'Çoktan seçmeli soru', essay: 'Açık uçlu soru', lesson: 'Ders sayfası' };

/** Plain text and an optional picture as a rich-text document (the studio's format). */
export function textDoc(text: string, picture?: Picture | null): Doc {
  const paragraphs = text.split(/\n{2,}/).map(part => part.trim()).filter(Boolean)
    .map(part => ({ type: 'paragraph', content: [{ type: 'text', text: part }] }));
  return { type: 'doc', content: [...paragraphs, ...(picture ? [{ type: 'image', attrs: { assetId: picture.assetId, alt: picture.alt, width: 100 } }] : [])] };
}

type Node = { type?: string; text?: string; attrs?: Record<string, unknown>; content?: Node[] };
/** The text of a document written here (paragraphs separated by an empty line). */
export function docText(doc: unknown): string {
  const flat = (node: Node): string => node.text ?? (node.content ?? []).map(flat).join('');
  return ((doc as Node | null)?.content ?? []).filter(node => node.type !== 'image').map(flat).filter(Boolean).join('\n\n');
}
export function docPicture(doc: unknown): Picture | null {
  const image = ((doc as Node | null)?.content ?? []).find(node => node.type === 'image');
  return image?.attrs?.['assetId'] ? { assetId: String(image.attrs['assetId']), alt: String(image.attrs['alt'] ?? '') } : null;
}

/**
 * One multiple-choice question in the content service's body format (one part). A number is the single right choice; a list
 * is every right choice (the student must mark all of them and no other).
 */
export function questionBody(stem: string, choices: string[], correct: number | number[], picture?: Picture | null) {
  const options = choices.map((text, i) => ({ id: `c${i}`, content: textDoc(text) }));
  const interaction = Array.isArray(correct)
    ? { type: 'multiple', correct: [...correct].sort((a, b) => a - b).map(i => `c${i}`), scoring: 'allOrNothing', choices: options }
    : { type: 'single', correct: `c${correct}`, choices: options };
  return { stem: textDoc(stem, picture), parts: [{ id: 'a', points: 1, interaction }] };
}
/** An open-ended question: the teacher reads and scores the answer. */
export function essayBody(stem: string, maxWords: number | null, picture?: Picture | null) {
  return { stem: textDoc(stem, picture), parts: [{ id: 'a', points: 1, interaction: { type: 'essay', ...(maxWords ? { maxWords } : {}) } }] };
}
/** A lesson page: what the student learns in it and its parts, one text block each. */
export function lessonBody(objectives: string, sections: Section[]) {
  return { ...(objectives.trim() ? { objectives: textDoc(objectives) } : {}),
    blocks: sections.map((section, i) => ({ id: `b${i + 1}`, type: 'text', content: textDoc(section.text.trim(), section.picture) })) };
}

/** Reads a body written here back into the form; null for anything richer (written in the studio). */
export function readBody(type: string, body: unknown): ContentForm | null {
  const empty = blank();
  const value = (body ?? {}) as { stem?: unknown; parts?: { interaction?: { type?: string; correct?: string | string[]; maxWords?: number; choices?: { id: string; content: unknown }[] } }[];
    objectives?: unknown; blocks?: { type?: string; content?: unknown }[] };
  if (type === 'Lesson') {
    const blocks = value.blocks ?? [];
    if (!blocks.length || blocks.length > MAX_SECTIONS || blocks.some(block => block.type !== 'text')) return null;
    return { ...empty, kind: 'lesson', objectives: docText(value.objectives),
      sections: blocks.map(block => ({ text: docText(block.content), picture: docPicture(block.content) })) };
  }
  if (type !== 'Question' || value.parts?.length !== 1) return null;
  const interaction = value.parts[0].interaction ?? {};
  const base = { ...empty, text: docText(value.stem), picture: docPicture(value.stem) };
  if (interaction.type === 'essay') return { ...base, kind: 'essay', maxWords: interaction.maxWords ?? null };
  const options = interaction.choices ?? [];
  if (!options.length || options.length > 5) return null;
  const texts = options.map(choice => docText(choice.content));
  if (interaction.type === 'multiple' && Array.isArray(interaction.correct)) {
    const right = interaction.correct;
    return { ...base, kind: 'choice', choices: texts, multiple: true, corrects: options.map((choice, i) => right.includes(choice.id) ? i : -1).filter(i => i >= 0) };
  }
  if (interaction.type !== 'single') return null;
  return { ...base, kind: 'choice', choices: texts, correct: Math.max(0, options.findIndex(choice => choice.id === interaction.correct)) };
}

/**
 * ADR-004 L4.2: İçeriklerim. A teacher writes multiple-choice and open-ended questions and lesson pages in their own library,
 * places them on a topic, edits them, publishes them without review (their students see them on the topic as "Öğretmeninden"),
 * offers them to the platform, and adds a picture. Everything goes to /api/content/v1/teacher (only the teacher's library).
 */
@Component({
  selector: 'staff-teacher-content', standalone: true, imports: [FormsModule, TeacherAnswersComponent, PagerComponent],
  template: `<section class="tc" aria-labelledby="tc-title">
    <h3 id="tc-title">İçeriklerim</h3>
    <p class="lp-muted">Yazdıklarınız incelemeye gitmeden yayımlanır; yalnız sizin öğrencileriniz konu sayfasında "Öğretmeninden" bölümünde görür.
      Sorularınıza verilen cevaplar sayfanın altında; ustalık puanına katılmaz.
      Beğendiklerinizi platforma önerebilirsiniz; editörler inceleyip herkese açabilir.</p>
    @if (error()) { <p class="lp-alert" role="alert">{{ error() }}</p> }
    @if (message()) { <p class="lp-ok" role="status">{{ message() }}</p> }
    @if (summary(); as s) {
      <p data-testid="library-usage">{{ s.items }}/{{ s.maxItems }} içerik, {{ mb(s.bytes) }}/{{ mb(s.maxBytes) }} MB dosya
        @if (s.library.closedAt) { <strong>. maxöğren paketiniz bittiği için öğrencileriniz içeriklerinizi şu an görmüyor; 90 gün içinde paket alırsanız geri gelir.</strong> }</p>
    }

    @if (total() || listFiltered()) {
      <form class="tc-row" role="search" aria-label="İçeriklerinizi süzün" (ngSubmit)="loadItems(1)">
        <label>Başlıkta ara<input type="search" name="itemSearch" maxlength="100" autocomplete="off" placeholder="Başlığın bir parçası" [ngModel]="listSearch()" (ngModelChange)="setListSearch($event)"></label>
        <label>Tür<select name="itemType" [ngModel]="listType()" (ngModelChange)="listType.set($event); loadItems(1)">
          <option value="">Bütün türler</option><option value="Question">Soru</option><option value="Lesson">Ders sayfası</option></select></label>
        <label>Durum<select name="itemStatus" [ngModel]="listStatus()" (ngModelChange)="listStatus.set($event); loadItems(1)">
          <option value="">Bütün durumlar</option><option value="Draft">Taslağı olanlar</option><option value="Published">Yayında olanlar</option></select></label>
        @if (listFiltered()) { <div><button type="button" (click)="clearList()">Süzgeçleri temizle</button></div> }
      </form>
    }
    <table class="lp-table"><thead><tr><th scope="col">İçerik</th><th scope="col">Tür</th><th scope="col">Durum</th><th scope="col"></th></tr></thead><tbody>
      @for (item of items(); track item.id) {
        <tr [attr.aria-current]="editing()?.id === item.id ? 'true' : null"><td>{{ item.title }}</td><td>{{ typeName(item.type) }}</td><td>{{ statusText(item) }}</td>
          <td class="lp-actions">
            @if (!item.isRetired) {
              <button type="button" [disabled]="busy()" (click)="edit(item)">Düzenle</button>
              @if (item.latestStatus === 'Draft') { <button type="button" class="lp-primary" [disabled]="busy()" (click)="act(item, 'publish')">Yayımla</button> }
              @if (item.publishedVersionNo) {
                <button type="button" [disabled]="busy()" (click)="act(item, 'suggest')">Platforma öner</button>
                <button type="button" [disabled]="busy()" (click)="act(item, 'retire')">Yayından kaldır</button>
              }
            }
          </td></tr>
      } @empty { <tr><td colspan="4" class="lp-muted">{{ listFiltered() ? 'Bu süzgeçlere uyan içerik yok.' : 'Henüz içeriğiniz yok. Aşağıdan ilk içeriğinizi yazın.' }}</td></tr> }
    </tbody></table>
    <staff-pager [page]="listPage()" [pageSize]="listPageSize" [total]="total()" label="İçerik" (go)="loadItems($event)" />

    <form class="lp-card tc-form" (ngSubmit)="save()" aria-labelledby="tc-new" data-testid="content-form">
      <div class="lp-actions"><h4 id="tc-new">{{ editing() ? 'Düzenle: ' + editing()!.title : 'Yeni içerik' }}</h4><span class="lp-space"></span>
        @if (editing()) { <button type="button" (click)="reset()">Vazgeç</button> }</div>
      <label>Tür<select name="kind" [(ngModel)]="form.kind" [disabled]="!!editing()">
        @for (k of kinds; track k) { <option [value]="k">{{ kindName(k) }}</option> }</select></label>
      <div class="tc-row">
        <label>Ders<select name="lesson" required [ngModel]="lessonId()" (ngModelChange)="openLesson($event)">
          <option value="" disabled>Ders seçin</option>@for (l of lessons(); track l.id) { <option [value]="l.id">{{ lessonName(l) }}</option> }</select></label>
        <label>Konu<select name="topic" required [ngModel]="topicId()" (ngModelChange)="topicId.set($event); outcomeId = ''" [disabled]="!tree()">
          <option value="" disabled>Konu seçin</option>@for (t of tree()?.topics ?? []; track t.id) { <option [value]="t.id">{{ t.name }}</option> }</select></label>
        <label>Kazanım{{ form.kind === 'lesson' ? ' (isteğe bağlı)' : '' }}<select name="outcome" [required]="form.kind !== 'lesson'" [(ngModel)]="outcomeId" [disabled]="!topicId()">
          <option value="">{{ form.kind === 'lesson' ? 'Kazanım yok' : 'Kazanım seçin' }}</option>@for (o of outcomes(); track o.id) { <option [value]="o.id">{{ o.code }} {{ o.name }}</option> }</select></label>
        @if (form.kind !== 'lesson') {
          <label>Zorluk<select name="difficulty" [(ngModel)]="difficulty">
            @for (d of [1, 2, 3, 4, 5]; track d) { <option [ngValue]="d">{{ d }}{{ d === 1 ? ' (kolay)' : d === 5 ? ' (zor)' : '' }}</option> }</select></label>
        }
      </div>
      <label>Başlık<input name="title" maxlength="200" required [(ngModel)]="title" placeholder="Örn. Kesirlerle toplama 1"></label>
      @if (form.kind === 'lesson') {
        <label>Bu derste öğrenci ne öğrenir? (isteğe bağlı)<textarea name="objectives" rows="2" [(ngModel)]="form.objectives"></textarea></label>
      }
      @if (form.kind === 'lesson') {
        @for (section of form.sections; track section; let i = $index) {
          <fieldset class="tc-section" [attr.data-testid]="'section-' + i"><legend>Bölüm {{ i + 1 }}</legend>
            <label>Metin<textarea [name]="'section' + i" rows="6" [(ngModel)]="section.text" aria-describedby="tc-text-hint"></textarea></label>
            <div class="tc-row">
              <label>Görsel (isteğe bağlı)<input type="file" [name]="'sectionPicture' + i" accept="image/png,image/jpeg,image/gif,image/webp" (change)="upload($event, section)"></label>
              @if (section.picture) {
                <label>Görselin açıklaması<input [name]="'sectionAlt' + i" maxlength="200" required [(ngModel)]="section.picture.alt" placeholder="Görselde ne var?"></label>
                <div><button type="button" (click)="section.picture = null">Görseli kaldır</button></div>
              }
            </div>
            <div class="lp-actions">
              <button type="button" [disabled]="i === 0" (click)="moveSection(i, -1)" [attr.aria-label]="'Bölüm ' + (i + 1) + ' yukarı taşı'">Yukarı taşı</button>
              <button type="button" [disabled]="i === form.sections.length - 1" (click)="moveSection(i, 1)" [attr.aria-label]="'Bölüm ' + (i + 1) + ' aşağı taşı'">Aşağı taşı</button>
              @if (form.sections.length > 1) { <button type="button" (click)="form.sections.splice(i, 1)" [attr.aria-label]="'Bölüm ' + (i + 1) + ' sil'">Bölümü sil</button> }
            </div>
          </fieldset>
        }
        <small id="tc-text-hint" class="lp-muted">Paragrafları boş bir satırla ayırın. Görsel, bölümün metninin altında görünür.</small>
        @if (form.sections.length < maxSections) { <div><button type="button" (click)="form.sections.push({ text: '', picture: null })">Bölüm ekle</button></div> }
      } @else {
        <label>Soru metni<textarea name="stem" rows="4" required [(ngModel)]="form.text" aria-describedby="tc-text-hint"></textarea></label>
        <small id="tc-text-hint" class="lp-muted">Paragrafları boş bir satırla ayırın.</small>
        <div class="tc-row">
          <label>Görsel (isteğe bağlı)<input type="file" name="picture" accept="image/png,image/jpeg,image/gif,image/webp" (change)="upload($event, form)"></label>
          @if (form.picture) {
            <label>Görselin açıklaması<input name="alt" maxlength="200" required [(ngModel)]="form.picture.alt" placeholder="Görselde ne var?"></label>
            <div><button type="button" (click)="form.picture = null">Görseli kaldır</button></div>
          }
        </div>
      }
      @if (form.kind === 'choice') {
        <label class="lp-check"><input type="checkbox" name="multiple" [(ngModel)]="form.multiple">Birden çok doğru cevap var</label>
        <fieldset><legend>{{ form.multiple ? 'Şıklar (doğru olanların hepsini işaretleyin)' : 'Şıklar (doğru olanı işaretleyin)' }}</legend>
          @if (form.multiple) { <p class="lp-muted">Öğrenci doğru şıkların hepsini işaretlerse ve başka şık işaretlemezse doğru sayılır.</p> }
          @for (c of form.choices; track $index; let i = $index) {
            <div class="tc-choice">
              @if (form.multiple) {
                <input type="checkbox" [name]="'right' + i" [id]="'c' + i" [checked]="form.corrects.includes(i)" (change)="toggleCorrect(i)" [attr.aria-label]="'Şık ' + letter(i) + ' doğru'">
              } @else {
                <input type="radio" name="correct" [id]="'c' + i" [value]="i" [(ngModel)]="form.correct" [attr.aria-label]="'Şık ' + letter(i) + ' doğru'">
              }
              <label [for]="'c' + i">{{ letter(i) }})</label><input [name]="'choice' + i" required [(ngModel)]="form.choices[i]" [attr.aria-label]="'Şık ' + letter(i)"></div>
          }
          <div class="lp-actions">
            @if (form.choices.length < 5) { <button type="button" (click)="form.choices.push('')">Şık ekle</button> }
            @if (form.choices.length > 2) { <button type="button" (click)="removeChoice()">Son şıkkı sil</button> }
          </div>
        </fieldset>
      }
      @if (form.kind === 'essay') {
        <label>En çok kaç sözcük? (isteğe bağlı)<input type="number" name="maxWords" min="1" max="5000" [(ngModel)]="form.maxWords"></label>
        <p class="lp-muted">Açık uçlu soruyu bilgisayar puanlamaz; cevaplar aşağıda "Öğrenci cevapları" bölümüne düşer, siz puan verirsiniz.</p>
      }
      <div class="lp-actions"><button type="submit" class="lp-primary" [disabled]="busy() || !ready()">{{ editing() ? 'Değişiklikleri taslak olarak kaydet' : 'Taslak olarak kaydet' }}</button>
        <button type="button" [disabled]="busy() || !ready()" (click)="save(true)">Kaydet ve yayımla</button></div>
    </form>

    <staff-teacher-answers />
  </section>`,
  changeDetection: ChangeDetectionStrategy.Eager,
  styles: [LEARNING_PANEL_STYLES, `.tc{display:grid;gap:12px;margin-top:16px}.tc-form{display:grid;gap:10px}.tc-form label{display:grid;gap:4px}
    .tc-row{display:grid;gap:10px;grid-template-columns:repeat(auto-fit,minmax(180px,1fr));align-items:end}
    .tc-choice{display:grid;grid-template-columns:auto auto 1fr;gap:8px;align-items:center;margin-bottom:6px}
    fieldset{border:1px solid var(--ds-line);border-radius:8px;padding:10px}.tc-section{display:grid;gap:8px}tr[aria-current]{background:var(--ds-soft)}h4{margin:0}`]
})
export class TeacherContentComponent {
  private readonly http = inject(HttpClient);
  private readonly root = `${environment.apiUrl}/content/v1/teacher`;
  readonly summary = signal<LibrarySummary | null>(null);
  readonly items = signal<ItemRow[]>([]);
  /** The list: a page at a time, narrowed by a part of the title, the type and the status. */
  readonly total = signal(0);
  readonly listPage = signal(1);
  readonly listPageSize = 20;
  readonly listSearch = signal('');
  readonly listType = signal('');
  readonly listStatus = signal('');
  readonly listFiltered = computed(() => !!(this.listSearch().trim() || this.listType() || this.listStatus()));
  private readonly typing = new Debounce();
  readonly lessons = signal<LessonOption[]>([]);
  readonly lessonId = signal('');
  readonly tree = signal<LessonTree | null>(null);
  readonly topicId = signal('');
  /** The item being edited; null while a new one is written. */
  readonly editing = signal<ItemDetail | null>(null);
  readonly busy = signal(false);
  readonly error = signal('');
  readonly message = signal('');
  readonly outcomes = computed(() => (this.tree()?.outcomes ?? []).filter(o => !this.topicId() || o.topicIds.includes(this.topicId())));
  readonly kinds: ContentKind[] = ['choice', 'essay', 'lesson'];
  readonly maxSections = MAX_SECTIONS;
  form: ContentForm = blank();
  title = ''; outcomeId = ''; difficulty = 3;

  constructor() {
    this.load();
    this.http.get<LessonOption[]>(`${this.root}/curriculum/lessons`).subscribe({ next: list => this.lessons.set(list), error: () => undefined });
  }

  typeName(type: string): string { return TYPE[type] ?? type; }
  kindName(kind: ContentKind): string { return KIND[kind]; }
  statusText(item: ItemRow): string {
    if (item.isRetired) return STATUS['Retired'];
    if (item.publishedVersionNo && item.latestStatus === 'Draft') return 'Yayında; yayımlanmamış değişiklik var';
    return STATUS[item.latestStatus] ?? item.latestStatus;
  }
  lessonName(l: LessonOption): string { return [l.examCode, l.grade ? `${l.grade}. sınıf` : null, l.name].filter(Boolean).join(', '); }
  letter(i: number): string { return 'ABCDE'[i]; }
  mb(bytes: number): string { return (bytes / 1024 / 1024).toLocaleString('tr-TR', { maximumFractionDigits: 1 }); }
  removeChoice(): void {
    const f = this.form; f.choices.pop();
    if (f.correct >= f.choices.length) f.correct = 0;
    f.corrects = f.corrects.filter(i => i < f.choices.length);
  }
  toggleCorrect(i: number): void { const f = this.form; f.corrects = f.corrects.includes(i) ? f.corrects.filter(x => x !== i) : [...f.corrects, i]; }
  ready(): boolean {
    const f = this.form;
    if (!this.title.trim() || !this.topicId()) return false;
    // A lesson page: every part has a text or a picture, and every picture its description.
    if (f.kind === 'lesson') return f.sections.every(part => (!!part.text.trim() || !!part.picture) && (!part.picture || !!part.picture.alt.trim()));
    return !!f.text.trim() && !!this.outcomeId && (f.kind !== 'choice' || (f.choices.every(c => c.trim()) && (!f.multiple || f.corrects.length > 0)))
      && (!f.picture || !!f.picture.alt.trim());
  }

  openLesson(id: string): Promise<void> {
    this.lessonId.set(id); this.topicId.set(''); this.outcomeId = ''; this.tree.set(null);
    return firstValueFrom(this.http.get<LessonTree>(`${this.root}/curriculum/lessons/${id}/tree`)).then(t => this.tree.set(t), e => this.error.set(problemText(e)));
  }

  moveSection(index: number, step: number): void {
    const list = this.form.sections; const to = index + step;
    if (to < 0 || to >= list.length) return;
    [list[index], list[to]] = [list[to], list[index]];
  }

  /** Uploads a picture for the question, or for one part of a lesson page. */
  upload(event: Event, target: { picture: Picture | null }): void {
    const file = (event.target as HTMLInputElement).files?.[0];
    if (!file) return;
    const data = new FormData(); data.append('file', file);
    this.run(this.http.post<{ id: string }>(`${this.root}/assets`, data), asset => {
      target.picture = { assetId: asset.id, alt: '' }; this.message.set('Görsel yüklendi; bir açıklama yazın.'); this.load();
    });
  }

  /** Opens an item in the form. One written in the studio with a richer body is not edited here. */
  async edit(item: ItemRow): Promise<void> {
    this.busy.set(true); this.error.set(''); this.message.set('');
    try {
      const detail = await firstValueFrom(this.http.get<ItemDetail>(`${this.root}/items/${item.id}`));
      const form = readBody(detail.type, detail.working.body);
      if (!form) { this.error.set('Bu içerik burada düzenlenemiyor; yalnız bu ekranda yazılan sorular ve ders sayfaları düzenlenir.'); return; }
      const place = detail.classification.classification;
      if (place.lessonId) await this.openLesson(place.lessonId);
      this.topicId.set(place.topicId ?? '');
      this.outcomeId = place.outcomes.find(o => o.role === 'Primary')?.nodeId ?? '';
      this.difficulty = place.difficulty ?? 3;
      this.form = form; this.title = detail.title; this.editing.set(detail);
    } catch (e) { this.error.set(problemText(e)); } finally { this.busy.set(false); }
  }

  /** Saves a new item or the edited one as a draft; with publish, the draft goes live at once. */
  async save(publish = false): Promise<void> {
    const tree = this.tree(); const topic = tree?.topics.find(t => t.id === this.topicId());
    if (!tree || !topic || !this.ready() || this.busy()) return;
    const f = this.form; const trimmed = (p: Picture | null) => p ? { assetId: p.assetId, alt: p.alt.trim() } : null;
    const picture = trimmed(f.picture);
    const body = f.kind === 'lesson' ? lessonBody(f.objectives, f.sections.map(part => ({ text: part.text, picture: trimmed(part.picture) })))
      : f.kind === 'essay' ? essayBody(f.text.trim(), f.maxWords, picture)
      : questionBody(f.text.trim(), f.choices.map(c => c.trim()), f.multiple ? f.corrects : f.correct, picture);
    const question = f.kind !== 'lesson';
    const classification = {
      examCodes: tree.lesson.examCode ? [tree.lesson.examCode] : [], grade: tree.lesson.grade, lessonId: tree.lesson.id, unitId: topic.unitId, topicId: topic.id,
      outcomes: this.outcomeId ? [{ nodeId: this.outcomeId, role: 'Primary' }] : [], difficulty: question ? this.difficulty : null,
      purpose: question ? 'Practice' : null, keywords: []
    };
    const title = this.title.trim();
    this.busy.set(true); this.error.set(''); this.message.set('');
    try {
      let item = this.editing();
      if (!item) {
        item = await firstValueFrom(this.http.post<ItemDetail>(`${this.root}/items`, { libraryId: '00000000-0000-0000-0000-000000000000',
          type: question ? 'Question' : 'Lesson', title, schemaVersion: 1, body, classification }));
      } else {
        const put = (path: string, payload: object) => firstValueFrom(this.http.put<ItemDetail>(`${this.root}/items/${item!.id}/${path}`, { revision: item!.revision, ...payload }));
        // A published item gets a new draft first; the published version stays live until the draft is published.
        if (item.working.version.status !== 'Draft')
          item = await firstValueFrom(this.http.post<ItemDetail>(`${this.root}/items/${item.id}/actions/new-draft`, { revision: item.revision }));
        item = await put('draft', { schemaVersion: 1, body });
        if (item.title !== title) item = await put('details', { title, sourceKind: item.sourceKind, sourceUrl: item.sourceUrl, license: item.license });
        item = await put('classification', { classification });
      }
      if (publish) await firstValueFrom(this.http.post<ItemDetail>(`${this.root}/items/${item.id}/actions/publish`, { revision: item.revision }));
      this.reset();
      this.message.set(publish ? 'Yayımlandı; öğrencileriniz konu sayfasında görür.' : 'Taslak kaydedildi. Yayımlayana kadar öğrencileriniz görmez.');
    } catch (e) { this.error.set(problemText(e)); } finally { this.busy.set(false); this.load(); }
  }

  act(item: ItemRow, action: 'publish' | 'suggest' | 'retire'): void {
    if (action === 'retire' && !globalThis.confirm?.(`"${item.title}" yayından kaldırılsın mı? Öğrencileriniz artık görmez ve bu geri alınamaz.`)) return;
    const done: Record<string, string> = { publish: 'Yayımlandı; öğrencileriniz konu sayfasında görür.', suggest: 'Platforma önerildi; editörler inceleyecek.', retire: 'Yayından kaldırıldı.' };
    this.run(this.http.post<ItemDetail>(`${this.root}/items/${item.id}/actions/${action}`, { revision: item.revision }), () => {
      if (this.editing()?.id === item.id) this.reset();
      this.message.set(done[action]); this.load();
    });
  }

  reset(): void { this.title = ''; this.form = { ...blank(), kind: this.form.kind }; this.editing.set(null); }

  setListSearch(text: string): void { this.listSearch.set(text); this.typing.run(() => this.loadItems(1)); }
  clearList(): void { this.listSearch.set(''); this.listType.set(''); this.listStatus.set(''); this.loadItems(1); }
  loadItems(page: number): void {
    const params: Record<string, string> = { page: String(page), pageSize: String(this.listPageSize) };
    if (this.listSearch().trim()) params['search'] = this.listSearch().trim();
    if (this.listType()) params['type'] = this.listType();
    if (this.listStatus()) params['status'] = this.listStatus();
    this.http.get<ItemPage>(`${this.root}/items`, { params }).subscribe({
      next: result => {
        // The last item of the last page went away: step back instead of showing an empty page.
        if (!result.items.length && result.total > 0 && page > 1) { this.loadItems(Math.ceil(result.total / this.listPageSize)); return; }
        this.items.set(result.items); this.total.set(result.total); this.listPage.set(result.page);
      }, error: () => undefined });
  }

  /** The library's usage and the page of the list the teacher is on. */
  private load(): void {
    this.http.get<LibrarySummary>(`${this.root}/library`).subscribe({ next: s => this.summary.set(s), error: e => this.error.set(problemText(e)) });
    this.loadItems(this.listPage());
  }

  private run<T>(request: Observable<T>, next: (value: T) => void): void {
    this.busy.set(true); this.error.set(''); this.message.set('');
    request.subscribe({ next: value => { this.busy.set(false); next(value); }, error: e => { this.busy.set(false); this.error.set(problemText(e)); } });
  }
}

function blank(): ContentForm {
  return { kind: 'choice', text: '', picture: null, choices: ['', '', '', ''], correct: 0, maxWords: null, objectives: '', multiple: false, corrects: [],
    sections: [{ text: '', picture: null }] };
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
