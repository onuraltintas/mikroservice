import { Component, computed, input, output } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { AssetResolver, RichTextComponent } from './rich-text';
import { JsonDoc } from './content-studio.service';

export type Interaction = Record<string, unknown> & { type: string };
type Item = { id: string; content: JsonDoc };

/** The interaction types of question/1 with their Turkish names; `form` ones have a dedicated form here. */
export const INTERACTIONS: { type: string; label: string; group: string; form: boolean }[] = [
  { type: 'single', label: 'Tek seçim (çoktan seçmeli)', group: 'Seçmeli', form: true },
  { type: 'multiple', label: 'Çoklu seçim', group: 'Seçmeli', form: true },
  { type: 'trueFalse', label: 'Doğru-yanlış', group: 'Seçmeli', form: true },
  { type: 'trueFalseTable', label: 'D/Y tablosu', group: 'Seçmeli', form: true },
  { type: 'shortText', label: 'Kısa yanıt', group: 'Yazılı yanıt', form: true },
  { type: 'numeric', label: 'Sayısal yanıt', group: 'Yazılı yanıt', form: true },
  { type: 'essay', label: 'Açık uçlu (dereceli puanlama)', group: 'Yazılı yanıt', form: true },
  { type: 'expression', label: 'Matematiksel ifade', group: 'Yazılı yanıt', form: false },
  { type: 'gapText', label: 'Boşluk: yazarak', group: 'Boşluk doldurma', form: false },
  { type: 'gapSelect', label: 'Boşluk: açılır liste', group: 'Boşluk doldurma', form: false },
  { type: 'gapDrag', label: 'Boşluk: sürükle-bırak', group: 'Boşluk doldurma', form: false },
  { type: 'gapMath', label: 'Boşluk: formül', group: 'Boşluk doldurma', form: false },
  { type: 'match', label: 'Eşleştirme', group: 'Eşleştirme ve sıralama', form: false },
  { type: 'classify', label: 'Sınıflandırma', group: 'Eşleştirme ve sıralama', form: false },
  { type: 'order', label: 'Sıralama', group: 'Eşleştirme ve sıralama', form: false },
  { type: 'hotspot', label: 'Görselde bölge seçme', group: 'Görsel ve metin', form: false },
  { type: 'imageLabel', label: 'Görsel etiketleme', group: 'Görsel ve metin', form: false },
  { type: 'hottext', label: 'Metinde işaretleme', group: 'Görsel ve metin', form: false },
  { type: 'plot', label: 'Koordinat düzleminde çizim', group: 'STEM', form: false },
  { type: 'geometry', label: 'Geometri çizimi', group: 'STEM', form: false },
  { type: 'numberLine', label: 'Sayı doğrusu', group: 'STEM', form: false },
  { type: 'chart', label: 'Grafik doldurma', group: 'STEM', form: false },
  { type: 'chemFormula', label: 'Kimya formülü', group: 'STEM', form: false },
  { type: 'molecule', label: 'Molekül çizimi', group: 'STEM', form: false },
  { type: 'audio', label: 'Sesli yanıt', group: 'Kayıt ve dosya', form: false },
  { type: 'upload', label: 'Dosya yükleme', group: 'Kayıt ve dosya', form: false }
];

const doc = (text = ''): JsonDoc => ({ type: 'doc', content: text ? [{ type: 'paragraph', content: [{ type: 'text', text }] }] : [] });
const letters = 'ABCDEFGHIJKLMNOPQRSTUVWXYZ';

/** A new interaction of a type, with the fields its form expects. */
export function newInteraction(type: string): Interaction {
  switch (type) {
    case 'single': return { type, choices: ['A', 'B', 'C', 'D'].map(id => ({ id, content: doc() })), correct: null };
    case 'multiple': return { type, choices: ['A', 'B', 'C', 'D'].map(id => ({ id, content: doc() })), correct: [], scoring: 'allOrNothing' };
    case 'trueFalse': return { type, correct: null };
    case 'trueFalseTable': return { type, statements: [{ id: 's1', content: doc() }, { id: 's2', content: doc() }], correct: {}, scoring: 'partial' };
    case 'shortText': return { type, accepted: [], caseSensitive: false, ignoreTurkishLetters: false };
    case 'numeric': return { type, answer: null, tolerance: 0, toleranceKind: 'absolute' };
    case 'essay': return { type, maxWords: 300, rubric: [] };
    default: return { type };
  }
}

/**
 * ADR-002 F1: the answer part of a question. The common types have forms; the others are written as their question/1 JSON
 * here (the server checks every field and the review lists what is missing) until their own editors arrive.
 */
@Component({
  selector: 'app-interaction-editor', standalone: true, imports: [FormsModule, RichTextComponent],
  template: `@let v = value();
  <div class="ie">
    @switch (v.type) {
      @case ('single') {
        <fieldset><legend>Şıklar ve doğru yanıt</legend>
          @for (c of items('choices'); track c.id; let i = $index) {
            <div class="choice"><label class="radio"><input type="radio" [name]="'correct-' + uid" [checked]="v['correct'] === c.id" (change)="set('correct', c.id)">{{ c.id }}</label>
              <app-rich-text [compact]="true" [label]="'Şık ' + c.id" [value]="c.content" [resolve]="resolve()" (changed)="setItem('choices', i, $event)" />
              <button type="button" class="ghost" (click)="removeItem('choices', i)" [disabled]="items('choices').length <= 2" [attr.aria-label]="'Şık ' + c.id + ' kaldır'">✕</button></div>
          }
          <button type="button" (click)="addItem('choices')" [disabled]="items('choices').length >= 10">Şık ekle</button>
          <label class="check"><input type="checkbox" [checked]="!!v['shuffle']" (change)="set('shuffle', $any($event.target).checked)">Şıkları öğrenciye karışık göster</label>
        </fieldset> }
      @case ('multiple') {
        <fieldset><legend>Şıklar ve doğru yanıtlar</legend>
          @for (c of items('choices'); track c.id; let i = $index) {
            <div class="choice"><label class="radio"><input type="checkbox" [checked]="correctList().includes(c.id)" (change)="toggleCorrect(c.id)">{{ c.id }}</label>
              <app-rich-text [compact]="true" [label]="'Şık ' + c.id" [value]="c.content" [resolve]="resolve()" (changed)="setItem('choices', i, $event)" />
              <button type="button" class="ghost" (click)="removeItem('choices', i)" [disabled]="items('choices').length <= 2" [attr.aria-label]="'Şık ' + c.id + ' kaldır'">✕</button></div>
          }
          <button type="button" (click)="addItem('choices')" [disabled]="items('choices').length >= 10">Şık ekle</button>
          <label>Puanlama<select [ngModel]="v['scoring']" (ngModelChange)="set('scoring', $event)"><option value="allOrNothing">Hepsi doğruysa tam puan</option><option value="partial">Kısmi puan</option></select></label>
        </fieldset> }
      @case ('trueFalse') {
        <fieldset><legend>Doğru yanıt</legend>
          <label class="radio"><input type="radio" [name]="'tf-' + uid" [checked]="v['correct'] === true" (change)="set('correct', true)">Doğru</label>
          <label class="radio"><input type="radio" [name]="'tf-' + uid" [checked]="v['correct'] === false" (change)="set('correct', false)">Yanlış</label>
        </fieldset> }
      @case ('trueFalseTable') {
        <fieldset><legend>İfadeler</legend>
          @for (s of items('statements'); track s.id; let i = $index) {
            <div class="choice"><app-rich-text [compact]="true" [label]="'İfade ' + (i + 1)" [value]="s.content" [resolve]="resolve()" (changed)="setItem('statements', i, $event)" />
              <select [ngModel]="tableAnswer(s.id)" (ngModelChange)="setTableAnswer(s.id, $event)" [attr.aria-label]="'İfade ' + (i + 1) + ' doğru mu'">
                <option [ngValue]="null">Seçin</option><option [ngValue]="true">Doğru</option><option [ngValue]="false">Yanlış</option></select>
              <button type="button" class="ghost" (click)="removeItem('statements', i)" [disabled]="items('statements').length <= 1" aria-label="İfadeyi kaldır">✕</button></div>
          }
          <button type="button" (click)="addItem('statements', 's')">İfade ekle</button>
        </fieldset> }
      @case ('shortText') {
        <fieldset><legend>Kabul edilen yanıtlar</legend>
          <label>Her satıra bir yanıt<textarea rows="3" [ngModel]="acceptedText()" (ngModelChange)="setAccepted($event)"></textarea></label>
          <label class="check"><input type="checkbox" [checked]="!!v['caseSensitive']" (change)="set('caseSensitive', $any($event.target).checked)">Büyük/küçük harf önemli</label>
          <label class="check"><input type="checkbox" [checked]="!!v['ignoreTurkishLetters']" (change)="set('ignoreTurkishLetters', $any($event.target).checked)">ç/c, ş/s… farkını yok say</label>
        </fieldset> }
      @case ('numeric') {
        <fieldset class="grid"><legend>Doğru sayı</legend>
          <label>Yanıt<input type="number" step="any" [ngModel]="v['answer']" (ngModelChange)="set('answer', $event)"></label>
          <label>Tolerans<input type="number" min="0" step="any" [ngModel]="v['tolerance']" (ngModelChange)="set('tolerance', $event)"></label>
          <label>Tolerans türü<select [ngModel]="v['toleranceKind']" (ngModelChange)="set('toleranceKind', $event)"><option value="absolute">Mutlak</option><option value="percent">Yüzde</option></select></label>
          <label>Birim<input maxlength="30" [ngModel]="v['unit'] ?? ''" (ngModelChange)="set('unit', $event || undefined)"></label>
        </fieldset> }
      @case ('essay') {
        <fieldset><legend>Açık uçlu yanıt</legend>
          <label>En çok sözcük<input type="number" min="1" max="5000" [ngModel]="v['maxWords']" (ngModelChange)="set('maxWords', $event)"></label>
          <p class="hint">Dereceli puanlama anahtarı: her ölçüt için en az iki düzey (puan ve açıklama).</p>
          @for (c of rubric(); track $index; let i = $index) {
            <div class="rubric"><label>Ölçüt<input [ngModel]="c.criterion" (ngModelChange)="setCriterion(i, $event)"></label>
              @for (l of c.levels; track $index; let j = $index) {
                <div class="level"><input type="number" min="0" max="100" aria-label="Puan" [ngModel]="l.points" (ngModelChange)="setLevel(i, j, 'points', $event)">
                  <input aria-label="Düzey açıklaması" [ngModel]="l.description" (ngModelChange)="setLevel(i, j, 'description', $event)"></div>
              }
              <button type="button" (click)="addLevel(i)">Düzey ekle</button><button type="button" class="ghost" (click)="removeCriterion(i)">Ölçütü kaldır</button></div>
          }
          <button type="button" (click)="addCriterion()">Ölçüt ekle</button>
        </fieldset> }
      @default {
        <fieldset><legend>{{ label() }} (question/1 JSON)</legend>
          <p class="hint">Bu türün kendi düzenleyicisi sonraki adımda geliyor. Alanları JSON olarak yazın; kaydedince sunucu her alanı denetler ve eksikleri listeler.</p>
          <textarea rows="10" spellcheck="false" [ngModel]="json()" (ngModelChange)="setJson($event)" [attr.aria-invalid]="jsonError() ? 'true' : null"></textarea>
          @if (jsonError()) { <p role="alert">{{ jsonError() }}</p> }
        </fieldset> }
    }
  </div>`,
  styles: [`.ie fieldset{border:1px solid var(--ui-brand-soft);border-radius:.5rem;padding:.75rem;display:grid;gap:.5rem}
    .ie .grid{grid-template-columns:repeat(auto-fit,minmax(10rem,1fr))}.choice{display:grid;grid-template-columns:auto 1fr auto;gap:.5rem;align-items:start}
    label{display:grid;gap:.25rem}.radio,.check{display:flex;align-items:center;gap:.35rem;min-height:44px}
    input,select,textarea,button{font:inherit;border:1px solid var(--ui-brand);border-radius:.4rem;padding:.45rem;min-height:40px;box-sizing:border-box}
    textarea{width:100%;font-family:ui-monospace,monospace}button{cursor:pointer;background:transparent}.ghost{border-color:transparent}
    .rubric{border-top:1px dashed var(--ui-brand-soft);padding-top:.5rem}.level{display:grid;grid-template-columns:6rem 1fr;gap:.5rem;margin:.25rem 0}
    .hint{color:var(--ui-text-muted);font-size:.9rem;margin:0}[role=alert]{color:var(--ui-danger)}`]
})
export class InteractionEditorComponent {
  readonly value = input.required<Interaction>();
  readonly resolve = input<AssetResolver>(() => Promise.reject());
  readonly changed = output<Interaction>();
  readonly uid = Math.random().toString(36).slice(2, 8);
  readonly label = computed(() => INTERACTIONS.find(x => x.type === this.value().type)?.label ?? this.value().type);
  readonly json = computed(() => JSON.stringify(this.value(), null, 2));
  readonly correctList = computed(() => (this.value()['correct'] as string[] | undefined) ?? []);
  readonly acceptedText = computed(() => ((this.value()['accepted'] as string[] | undefined) ?? []).join('\n'));
  readonly rubric = computed(() => (this.value()['rubric'] as { criterion: string; levels: { points: number; description: string }[] }[] | undefined) ?? []);
  jsonError = () => this.error;
  private error = '';

  items(field: string) { return (this.value()[field] as Item[] | undefined) ?? []; }
  private emit(patch: Record<string, unknown>) { this.changed.emit({ ...this.value(), ...patch }); }
  set(field: string, value: unknown) { this.emit({ [field]: value }); }
  setItem(field: string, index: number, content: JsonDoc) { this.emit({ [field]: this.items(field).map((x, i) => i === index ? { ...x, content } : x) }); }
  addItem(field: string, prefix?: string) {
    const list = this.items(field);
    const used = new Set(list.map(x => x.id));
    let next = list.length + 1;
    while (prefix && used.has(prefix + next)) next++;
    const id = prefix ? prefix + next : [...letters].find(l => !used.has(l))!;
    this.emit({ [field]: [...list, { id, content: doc() }] });
  }
  removeItem(field: string, index: number) {
    const removed = this.items(field)[index]?.id;
    const patch: Record<string, unknown> = { [field]: this.items(field).filter((_, i) => i !== index) };
    const correct = this.value()['correct'];
    if (correct === removed) patch['correct'] = null;
    else if (Array.isArray(correct)) patch['correct'] = correct.filter(x => x !== removed);
    else if (correct && typeof correct === 'object' && removed) { const map = { ...(correct as Record<string, boolean>) }; delete map[removed]; patch['correct'] = map; }
    this.emit(patch);
  }
  toggleCorrect(id: string) { const list = this.correctList(); this.set('correct', list.includes(id) ? list.filter(x => x !== id) : [...list, id]); }
  tableAnswer(id: string) { return ((this.value()['correct'] as Record<string, boolean> | undefined) ?? {})[id] ?? null; }
  setTableAnswer(id: string, value: boolean | null) {
    const map = { ...((this.value()['correct'] as Record<string, boolean> | undefined) ?? {}) };
    if (value === null) delete map[id]; else map[id] = value;
    this.set('correct', map);
  }
  setAccepted(text: string) { this.set('accepted', text.split('\n').map(x => x.trim()).filter(Boolean)); }
  addCriterion() { this.set('rubric', [...this.rubric(), { criterion: '', levels: [{ points: 0, description: '' }, { points: 1, description: '' }] }]); }
  removeCriterion(i: number) { this.set('rubric', this.rubric().filter((_, k) => k !== i)); }
  setCriterion(i: number, criterion: string) { this.set('rubric', this.rubric().map((c, k) => k === i ? { ...c, criterion } : c)); }
  addLevel(i: number) { this.set('rubric', this.rubric().map((c, k) => k === i ? { ...c, levels: [...c.levels, { points: 0, description: '' }] } : c)); }
  setLevel(i: number, j: number, field: 'points' | 'description', value: unknown) {
    this.set('rubric', this.rubric().map((c, k) => k !== i ? c : { ...c, levels: c.levels.map((l, m) => m === j ? { ...l, [field]: value } : l) }));
  }
  setJson(text: string) {
    try {
      const parsed = JSON.parse(text);
      if (!parsed || typeof parsed !== 'object' || parsed.type !== this.value().type) { this.error = `Nesne olmalı ve "type": "${this.value().type}" taşımalı.`; return; }
      this.error = ''; this.changed.emit(parsed);
    } catch { this.error = 'Geçerli bir JSON değil.'; }
  }
}
