import { Component, computed, input, output, ChangeDetectionStrategy } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { AssetResolver, RichTextComponent, RichViewComponent } from './rich-text';
import { MathInputComponent } from './math-input';
import { ImageRegionsComponent, Region, Target } from './image-regions';
import { NgTemplateOutlet } from '@angular/common';
import { BoardEditorComponent } from './board-editor';
import { MoleculeInputComponent } from './molecule-input';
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
  { type: 'expression', label: 'Matematiksel ifade', group: 'Yazılı yanıt', form: true },
  { type: 'gapText', label: 'Boşluk: yazarak', group: 'Boşluk doldurma', form: true },
  { type: 'gapSelect', label: 'Boşluk: açılır liste', group: 'Boşluk doldurma', form: true },
  { type: 'gapDrag', label: 'Boşluk: sürükle-bırak', group: 'Boşluk doldurma', form: true },
  { type: 'gapMath', label: 'Boşluk: formül', group: 'Boşluk doldurma', form: true },
  { type: 'match', label: 'Eşleştirme', group: 'Eşleştirme ve sıralama', form: true },
  { type: 'classify', label: 'Sınıflandırma', group: 'Eşleştirme ve sıralama', form: true },
  { type: 'order', label: 'Sıralama', group: 'Eşleştirme ve sıralama', form: true },
  { type: 'hotspot', label: 'Görselde bölge seçme', group: 'Görsel ve metin', form: true },
  { type: 'imageLabel', label: 'Görsel etiketleme', group: 'Görsel ve metin', form: true },
  { type: 'hottext', label: 'Metinde işaretleme', group: 'Görsel ve metin', form: true },
  { type: 'plot', label: 'Koordinat düzleminde çizim', group: 'STEM', form: true },
  { type: 'geometry', label: 'Geometri çizimi', group: 'STEM', form: true },
  { type: 'numberLine', label: 'Sayı doğrusu', group: 'STEM', form: true },
  { type: 'chart', label: 'Grafik doldurma', group: 'STEM', form: true },
  { type: 'chemFormula', label: 'Kimya formülü', group: 'STEM', form: true },
  { type: 'molecule', label: 'Molekül çizimi', group: 'STEM', form: true },
  { type: 'audio', label: 'Sesli yanıt', group: 'Kayıt ve dosya', form: true },
  { type: 'upload', label: 'Dosya yükleme', group: 'Kayıt ve dosya', form: true }
];

/** The file kinds an upload answer may take (the server's list). */
export const UPLOAD_TYPES: [string, string][] = [['application/pdf', 'PDF'], ['image/jpeg', 'JPEG görsel'], ['image/png', 'PNG görsel'], ['image/webp', 'WebP görsel'],
  ['audio/mpeg', 'MP3 ses'], ['audio/mp4', 'M4A ses'], ['video/mp4', 'MP4 video'],
  ['application/vnd.openxmlformats-officedocument.wordprocessingml.document', 'Word'],
  ['application/vnd.openxmlformats-officedocument.spreadsheetml.sheet', 'Excel'],
  ['application/vnd.openxmlformats-officedocument.presentationml.presentation', 'PowerPoint']];

/** Which text tools an answer type needs in the stem (gaps or hottext). */
export function slotKind(type: string): 'gap' | 'hottext' | null {
  return type.startsWith('gap') ? 'gap' : type === 'hottext' ? 'hottext' : null;
}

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
    case 'expression': return { type, answer: '', check: 'equivalent' };
    case 'gapText': case 'gapSelect': case 'gapMath': return { type, gaps: [] };
    case 'gapDrag': return { type, tokens: [{ id: 't1', content: doc() }, { id: 't2', content: doc() }], gaps: [], reuseTokens: false };
    case 'match': return { type, left: [{ id: 'l1', content: doc() }, { id: 'l2', content: doc() }], right: [{ id: 'r1', content: doc() }, { id: 'r2', content: doc() }],
      pairs: [], oneToMany: false, scoring: 'partial' };
    case 'classify': return { type, categories: [{ id: 'c1', content: doc() }, { id: 'c2', content: doc() }], items: [{ id: 'i1', content: doc() }], correct: {}, scoring: 'partial' };
    case 'order': return { type, items: [{ id: 'o1', content: doc() }, { id: 'o2', content: doc() }, { id: 'o3', content: doc() }], correctOrder: ['o1', 'o2', 'o3'], scoring: 'allOrNothing' };
    case 'hottext': return { type, correct: [] };
    case 'chemFormula': return { type, answer: '', check: 'exact' };
    case 'audio': return { type, maxSeconds: 60, rubric: [] };
    case 'upload': return { type, accept: ['application/pdf', 'image/jpeg', 'image/png'], maxMegabytes: 10, rubric: [] };
    case 'plot': case 'geometry': return { type, board: { xMin: -10, xMax: 10, yMin: -10, yMax: 10, grid: true, axes: true }, expected: [], tolerance: 0.25 };
    case 'molecule': return { type, answer: '', check: 'sameStructure' };
    case 'hotspot': return { type, image: null, regions: [], correct: [] };
    case 'imageLabel': return { type, image: null, mode: 'text', targets: [] };
    case 'numberLine': return { type, min: 0, max: 10, step: 1, expected: [] };
    case 'chart': return { type, chartKind: 'bar', categories: [], answer: [], tolerance: 0 };
    default: return { type };
  }
}

/**
 * ADR-002 F1: the answer part of a question: a form for each of the 26 question/1 interaction types (formulas with MathLive,
 * drawings on a JSXGraph board, regions on an image, molecules as SMILES). An unknown type falls back to its JSON.
 */
@Component({
  selector: 'app-interaction-editor', standalone: true, imports: [FormsModule, NgTemplateOutlet, RichTextComponent, RichViewComponent, MathInputComponent, ImageRegionsComponent, BoardEditorComponent, MoleculeInputComponent],
  template: `@let v = value();
  <ng-template #imagePick>
    <div class="row3">@if (imageId()) { <span>Görsel: {{ imageAlt() || 'alternatif metin yok' }}</span> } @else { <span class="hint">Görsel seçilmedi.</span> }
      @if (imagePicker()) { <button type="button" (click)="chooseImage()">{{ imageId() ? 'Görseli değiştir' : 'Görsel seç' }}</button> }</div>
  </ng-template>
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
          @if (parameters().length) {
            <label class="check wide"><input type="checkbox" [checked]="isFormula()" (change)="set('answer', $any($event.target).checked ? { formula: '' } : null)">Yanıt parametrelerden hesaplanır ({{ parameters().join(', ') }})</label>
          }
          @if (isFormula()) { <label>Formül<input [ngModel]="formula()" (ngModelChange)="set('answer', { formula: $event })" placeholder="ör. a*b + 2" spellcheck="false"></label> }
          @else { <label>Yanıt<input type="number" step="any" [ngModel]="v['answer']" (ngModelChange)="set('answer', $event)"></label> }
          <label>Tolerans<input type="number" min="0" step="any" [ngModel]="v['tolerance']" (ngModelChange)="set('tolerance', $event)"></label>
          <label>Tolerans türü<select [ngModel]="v['toleranceKind']" (ngModelChange)="set('toleranceKind', $event)"><option value="absolute">Mutlak</option><option value="percent">Yüzde</option></select></label>
          <label>Ondalık basamak<input type="number" min="0" max="10" [ngModel]="v['decimals']" (ngModelChange)="set('decimals', $event ?? undefined)"></label>
          <label>Birim<input maxlength="30" [ngModel]="v['unit'] ?? ''" (ngModelChange)="set('unit', $event || undefined)"></label>
        </fieldset> }
      @case ('essay') {
        <fieldset><legend>Açık uçlu yanıt</legend>
          <label>En çok sözcük<input type="number" min="1" max="5000" [ngModel]="v['maxWords']" (ngModelChange)="set('maxWords', $event)"></label>
        </fieldset> }
      @case ('expression') {
        <fieldset><legend>Doğru ifade</legend>
          <app-math-input label="Doğru ifade" [value]="str('answer')" (changed)="set('answer', $event)" />
          <label>Denetim<select [ngModel]="v['check']" (ngModelChange)="set('check', $event)"><option value="equivalent">Eşdeğer ifadeler de doğru (2x+2 = 2(x+1))</option><option value="exact">Yalnız aynı yazım</option></select></label>
        </fieldset> }
      @case ('chemFormula') {
        <fieldset><legend>Doğru formül ya da denklem</legend>
          <label>mhchem yazımıyla (ör. 2H2 + O2 -> 2H2O)<input maxlength="500" [ngModel]="str('answer')" (ngModelChange)="set('answer', $event)" spellcheck="false"></label>
          @if (str('answer')) { <div class="ce" aria-label="Formülün görünümü"><app-rich-view [doc]="ce(str('answer'))" /></div> }
          <label>Denetim<select [ngModel]="v['check']" (ngModelChange)="set('check', $event)"><option value="exact">Aynı yazım</option><option value="sameSpecies">Aynı maddeler ve katsayılar (sıra önemsiz)</option></select></label>
        </fieldset> }
      @case ('hottext') {
        <fieldset><legend>Öğrencinin işaretlemesi gerekenler</legend>
          <p class="hint">Soru kökünde bir sözcüğü ya da cümleyi seçip "Seçimi işaretlenebilir yap" düğmesine basın; burada doğru olanları seçin.</p>
          @for (h of slots().hottext; track h.id) {
            <label class="check"><input type="checkbox" [checked]="correctList().includes(h.id)" (change)="toggleCorrect(h.id)">{{ h.text }} <small>({{ h.id }})</small></label>
          } @empty { <p class="hint">Metinde henüz işaretlenebilir yer yok.</p> }
          <label>En çok kaç yer işaretlenebilir<input type="number" min="1" max="30" [ngModel]="v['maxSelect']" (ngModelChange)="set('maxSelect', $event || undefined)"></label>
        </fieldset> }
      @case ('gapText') {
        <fieldset><legend>Boşlukların yanıtları</legend>
          <p class="hint">Soru kökünde imlecin olduğu yere "Boşluk ekle" ile boşluk koyun.</p>
          @for (g of gapRows(); track g.id) {
            <div class="gap-row"><strong>[{{ g.id }}]</strong>
              <label>Kabul edilen yanıtlar (her satıra bir)<textarea rows="2" [ngModel]="lines(g.data['accepted'])" (ngModelChange)="setGap(g.id, { accepted: toLines($event) })"></textarea></label>
              <label class="check"><input type="checkbox" [checked]="!!g.data['caseSensitive']" (change)="setGap(g.id, { caseSensitive: $any($event.target).checked })">Büyük/küçük harf önemli</label>
              <label class="check"><input type="checkbox" [checked]="!!g.data['ignoreTurkishLetters']" (change)="setGap(g.id, { ignoreTurkishLetters: $any($event.target).checked })">ç/c, ş/s… farkını yok say</label></div>
          } @empty { <p class="hint">Metinde henüz boşluk yok.</p> }
        </fieldset> }
      @case ('gapSelect') {
        <fieldset><legend>Boşlukların seçenekleri</legend>
          @for (g of gapRows(); track g.id) {
            <div class="gap-row"><strong>[{{ g.id }}]</strong>
              <label>Seçenekler (her satıra bir)<textarea rows="3" [ngModel]="lines(g.data['options'])" (ngModelChange)="setGap(g.id, { options: toLines($event), correct: null })"></textarea></label>
              <label>Doğru seçenek<select [ngModel]="g.data['correct'] ?? null" (ngModelChange)="setGap(g.id, { correct: $event })"><option [ngValue]="null">Seçin</option>
                @for (o of asList(g.data['options']); track $index; let k = $index) { <option [ngValue]="k">{{ o }}</option> }</select></label></div>
          } @empty { <p class="hint">Soru kökünde "Boşluk ekle" ile boşluk koyun.</p> }
        </fieldset> }
      @case ('gapMath') {
        <fieldset><legend>Boşlukların doğru ifadeleri</legend>
          @for (g of gapRows(); track g.id) {
            <div class="gap-row"><app-math-input [label]="'[' + g.id + ']'" [value]="$any(g.data['answer']) ?? ''" (changed)="setGap(g.id, { answer: $event })" />
              <label>Denetim<select [ngModel]="g.data['check'] ?? 'equivalent'" (ngModelChange)="setGap(g.id, { check: $event })"><option value="equivalent">Eşdeğer</option><option value="exact">Aynı yazım</option></select></label></div>
          } @empty { <p class="hint">Soru kökünde "Boşluk ekle" ile boşluk koyun.</p> }
        </fieldset> }
      @case ('gapDrag') {
        <fieldset><legend>Kartlar</legend>
          @for (t of items('tokens'); track t.id; let i = $index) {
            <div class="choice"><span class="tag">{{ t.id }}</span><app-rich-text [compact]="true" [label]="'Kart ' + t.id" [value]="t.content" [resolve]="resolve()" (changed)="setItem('tokens', i, $event)" />
              <button type="button" class="ghost" (click)="removeItem('tokens', i)" [disabled]="items('tokens').length <= 1" [attr.aria-label]="'Kart ' + t.id + ' kaldır'">✕</button></div>
          }
          <button type="button" (click)="addItem('tokens', 't')">Kart ekle</button>
          <label class="check"><input type="checkbox" [checked]="!!v['reuseTokens']" (change)="set('reuseTokens', $any($event.target).checked)">Bir kart birden çok boşlukta kullanılabilir</label>
        </fieldset>
        <fieldset><legend>Boşluklara gelecek kartlar</legend>
          @for (g of gapRows(); track g.id) {
            <label>[{{ g.id }}]<select [ngModel]="g.data['correct'] ?? null" (ngModelChange)="setGap(g.id, { correct: $event })"><option [ngValue]="null">Seçin</option>
              @for (t of items('tokens'); track t.id) { <option [ngValue]="t.id">{{ t.id }}: {{ plain(t.content) }}</option> }</select></label>
          } @empty { <p class="hint">Soru kökünde "Boşluk ekle" ile boşluk koyun.</p> }
        </fieldset> }
      @case ('match') {
        <div class="two">
          @for (side of ['left', 'right']; track side) {
            <fieldset><legend>{{ side === 'left' ? 'Sol sütun' : 'Sağ sütun' }}</legend>
              @for (c of items(side); track c.id; let i = $index) {
                <div class="choice"><span class="tag">{{ c.id }}</span><app-rich-text [compact]="true" [label]="c.id" [value]="c.content" [resolve]="resolve()" (changed)="setItem(side, i, $event)" />
                  <button type="button" class="ghost" (click)="removeItem(side, i)" [disabled]="items(side).length <= 1" [attr.aria-label]="c.id + ' kaldır'">✕</button></div>
              }
              <button type="button" (click)="addItem(side, side === 'left' ? 'l' : 'r')">Ekle</button>
            </fieldset>
          }
        </div>
        <fieldset><legend>Doğru eşleşmeler</legend>
          <label class="check"><input type="checkbox" [checked]="!!v['oneToMany']" (change)="set('oneToMany', $any($event.target).checked)">Soldaki bir öğe birden çok öğeyle eşleşebilir</label>
          <table><thead><tr><th scope="col"></th>@for (r of items('right'); track r.id) { <th scope="col">{{ r.id }}</th> }</tr></thead><tbody>
            @for (l of items('left'); track l.id) { <tr><th scope="row">{{ l.id }} <small>{{ plain(l.content) }}</small></th>
              @for (r of items('right'); track r.id) { <td><input type="checkbox" [checked]="paired(l.id, r.id)" (change)="togglePair(l.id, r.id)" [attr.aria-label]="l.id + ' ile ' + r.id"></td> }</tr> }
          </tbody></table>
          <label>Puanlama<select [ngModel]="v['scoring']" (ngModelChange)="set('scoring', $event)"><option value="partial">Her doğru eşleşmeye kısmi puan</option><option value="allOrNothing">Hepsi doğruysa tam puan</option></select></label>
        </fieldset> }
      @case ('classify') {
        <div class="two">
          <fieldset><legend>Gruplar</legend>
            @for (c of items('categories'); track c.id; let i = $index) {
              <div class="choice"><span class="tag">{{ c.id }}</span><app-rich-text [compact]="true" [label]="'Grup ' + c.id" [value]="c.content" [resolve]="resolve()" (changed)="setItem('categories', i, $event)" />
                <button type="button" class="ghost" (click)="removeItem('categories', i)" [disabled]="items('categories').length <= 2" aria-label="Grubu kaldır">✕</button></div>
            }
            <button type="button" (click)="addItem('categories', 'c')">Grup ekle</button>
          </fieldset>
          <fieldset><legend>Öğeler ve grupları</legend>
            @for (c of items('items'); track c.id; let i = $index) {
              <div class="choice"><app-rich-text [compact]="true" [label]="'Öğe ' + c.id" [value]="c.content" [resolve]="resolve()" (changed)="setItem('items', i, $event)" />
                <select [ngModel]="mapValue(c.id)" (ngModelChange)="setMap(c.id, $event)" [attr.aria-label]="'Öğe ' + c.id + ' grubu'"><option [ngValue]="null">Grup</option>
                  @for (g of items('categories'); track g.id) { <option [ngValue]="g.id">{{ g.id }}: {{ plain(g.content) }}</option> }</select>
                <button type="button" class="ghost" (click)="removeItem('items', i)" [disabled]="items('items').length <= 1" aria-label="Öğeyi kaldır">✕</button></div>
            }
            <button type="button" (click)="addItem('items', 'i')">Öğe ekle</button>
          </fieldset>
        </div>
        <label>Puanlama<select [ngModel]="v['scoring']" (ngModelChange)="set('scoring', $event)"><option value="partial">Her doğru öğeye kısmi puan</option><option value="allOrNothing">Hepsi doğruysa tam puan</option></select></label> }
      @case ('order') {
        <fieldset><legend>Öğeler, doğru sırasıyla</legend>
          <p class="hint">Öğeleri doğru sırayla yazın; öğrenciye karışık gelir.</p>
          @for (c of items('items'); track c.id; let i = $index) {
            <div class="choice order"><span class="tag">{{ i + 1 }}</span><app-rich-text [compact]="true" [label]="(i + 1) + '. öğe'" [value]="c.content" [resolve]="resolve()" (changed)="setItem('items', i, $event)" />
              <span class="moves"><button type="button" class="ghost" (click)="move(i, -1)" [disabled]="i === 0" aria-label="Yukarı taşı">↑</button>
                <button type="button" class="ghost" (click)="move(i, 1)" [disabled]="i === items('items').length - 1" aria-label="Aşağı taşı">↓</button>
                <button type="button" class="ghost" (click)="removeItem('items', i)" [disabled]="items('items').length <= 2" aria-label="Öğeyi kaldır">✕</button></span></div>
          }
          <button type="button" (click)="addItem('items', 'o')">Öğe ekle</button>
          <label>Puanlama<select [ngModel]="v['scoring']" (ngModelChange)="set('scoring', $event)"><option value="allOrNothing">Sıra tamamen doğruysa tam puan</option><option value="partial">Doğru yerdeki her öğeye kısmi puan</option></select></label>
        </fieldset> }
      @case ('hotspot') {
        <fieldset><legend>Görsel ve bölgeler</legend>
          <ng-container *ngTemplateOutlet="imagePick" />
          <app-image-regions [assetId]="imageId()" [alt]="imageAlt()" [resolve]="resolve()" mode="regions" [regions]="regionList()" [marked]="correctList()" (drawn)="addRegion($event)" />
          @for (r of regionList(); track r.id; let i = $index) {
            <div class="row3"><label class="check"><input type="checkbox" [checked]="correctList().includes(r.id)" (change)="toggleCorrect(r.id)">{{ r.id }} doğru bölge</label>
              <label>Konum (x1, y1, x2, y2; 0–1)<input [ngModel]="r.coords.join(', ')" (ngModelChange)="setRegion(i, $event)" spellcheck="false"></label>
              <button type="button" class="ghost" (click)="removeRegion(i)" [attr.aria-label]="'Bölge ' + r.id + ' kaldır'">✕</button></div>
          }
          <button type="button" (click)="addRegion([0.4, 0.4, 0.6, 0.6])">Bölgeyi sayıyla ekle</button>
          <label>En çok kaç bölge seçilebilir<input type="number" min="1" max="30" [ngModel]="v['maxSelect']" (ngModelChange)="set('maxSelect', $event || undefined)"></label>
        </fieldset> }
      @case ('imageLabel') {
        <fieldset><legend>Görsel ve etiket kutuları</legend>
          <ng-container *ngTemplateOutlet="imagePick" />
          <label>Öğrenci etiketi nasıl yazar<select [ngModel]="v['mode']" (ngModelChange)="setLabelMode($event)">
            <option value="text">Yazarak</option><option value="select">Listeden seçerek</option><option value="drag">Kart sürükleyerek</option></select></label>
          <app-image-regions [assetId]="imageId()" [alt]="imageAlt()" [resolve]="resolve()" mode="targets" [targets]="targetList()" (placed)="addTarget($event)" />
          @if (v['mode'] === 'drag') {
            <div class="gap-row"><strong>Kartlar</strong>
              @for (t of items('tokens'); track t.id; let i = $index) {
                <div class="choice"><span class="tag">{{ t.id }}</span><app-rich-text [compact]="true" [label]="'Kart ' + t.id" [value]="t.content" [resolve]="resolve()" (changed)="setItem('tokens', i, $event)" />
                  <button type="button" class="ghost" (click)="removeItem('tokens', i)" [disabled]="items('tokens').length <= 1" aria-label="Kartı kaldır">✕</button></div>
              }
              <button type="button" (click)="addItem('tokens', 't')">Kart ekle</button></div>
          }
          @for (t of targetList(); track t.id; let i = $index) {
            <div class="gap-row"><div class="row3"><strong>{{ t.id }}</strong><span class="hint">x {{ t.x }}, y {{ t.y }}</span>
              <button type="button" class="ghost" (click)="removeTarget(i)" [attr.aria-label]="'Etiket ' + t.id + ' kaldır'">✕</button></div>
              @switch (v['mode']) {
                @case ('select') {
                  <label>Seçenekler (her satıra bir)<textarea rows="2" [ngModel]="lines(t['options'])" (ngModelChange)="setTarget(i, { options: toLines($event), correct: null })"></textarea></label>
                  <label>Doğru seçenek<select [ngModel]="t['correct'] ?? null" (ngModelChange)="setTarget(i, { correct: $event })"><option [ngValue]="null">Seçin</option>
                    @for (o of asList(t['options']); track $index; let k = $index) { <option [ngValue]="k">{{ o }}</option> }</select></label> }
                @case ('drag') {
                  <label>Gelecek kart<select [ngModel]="t['correct'] ?? null" (ngModelChange)="setTarget(i, { correct: $event })"><option [ngValue]="null">Seçin</option>
                    @for (k of items('tokens'); track k.id) { <option [ngValue]="k.id">{{ k.id }}: {{ plain(k.content) }}</option> }</select></label> }
                @default {
                  <label>Kabul edilen yanıtlar (her satıra bir)<textarea rows="2" [ngModel]="lines(t['accepted'])" (ngModelChange)="setTarget(i, { accepted: toLines($event) })"></textarea></label> }
              }
            </div>
          }
        </fieldset> }
      @case ('plot') {
        <fieldset><legend>Koordinat düzlemi ve beklenen çizim</legend>
          <app-board-editor [board]="$any(v['board'])" [expected]="$any(v['expected'])" [allowed]="plotKinds" (boardChanged)="set('board', $event)" (expectedChanged)="set('expected', $event)" />
          <label>Tolerans (birim)<input type="number" min="0" step="any" [ngModel]="v['tolerance']" (ngModelChange)="set('tolerance', $event)"></label>
        </fieldset> }
      @case ('geometry') {
        <fieldset><legend>Çizim alanı ve beklenen geometrik çizim</legend>
          <app-board-editor [board]="$any(v['board'])" [expected]="$any(v['expected'])" [allowed]="geometryKinds" (boardChanged)="set('board', $event)" (expectedChanged)="set('expected', $event)" />
          <label>Tolerans (birim)<input type="number" min="0" step="any" [ngModel]="v['tolerance']" (ngModelChange)="set('tolerance', $event)"></label>
        </fieldset> }
      @case ('molecule') {
        <fieldset><legend>Doğru molekül</legend>
          <app-molecule-input [value]="str('answer')" (changed)="set('answer', $event)" />
          <label>Denetim<select [ngModel]="v['check']" (ngModelChange)="set('check', $event)"><option value="sameStructure">Aynı yapı</option><option value="sameFormula">Aynı kapalı formül</option></select></label>
        </fieldset> }
      @case ('numberLine') {
        <fieldset class="grid"><legend>Sayı doğrusu</legend>
          <label>En küçük<input type="number" step="any" [ngModel]="v['min']" (ngModelChange)="set('min', $event)"></label>
          <label>En büyük<input type="number" step="any" [ngModel]="v['max']" (ngModelChange)="set('max', $event)"></label>
          <label>Adım<input type="number" min="0" step="any" [ngModel]="v['step']" (ngModelChange)="set('step', $event)"></label>
        </fieldset>
        <fieldset><legend>Öğrencinin işaretlemesi gerekenler</legend>
          @for (e of expected(); track $index; let i = $index) {
            <div class="row3"><select [ngModel]="e['kind']" (ngModelChange)="setExpected(i, { kind: $event })" aria-label="Tür"><option value="point">Nokta</option><option value="interval">Aralık</option></select>
              @if (e['kind'] === 'interval') { <input type="number" step="any" aria-label="Başlangıç" [ngModel]="e['from']" (ngModelChange)="setExpected(i, { from: $event })">
                <input type="number" step="any" aria-label="Bitiş" [ngModel]="e['to']" (ngModelChange)="setExpected(i, { to: $event })"> }
              @else { <input type="number" step="any" aria-label="Değer" [ngModel]="e['value']" (ngModelChange)="setExpected(i, { value: $event })"> }
              <button type="button" class="ghost" (click)="removeExpected(i)" aria-label="Kaldır">✕</button></div>
          }
          <button type="button" (click)="addExpected({ kind: 'point', value: 0 })">İşaret ekle</button>
        </fieldset> }
      @case ('chart') {
        <fieldset><legend>Doldurulacak grafik</legend>
          <label>Grafik türü<select [ngModel]="v['chartKind']" (ngModelChange)="set('chartKind', $event)"><option value="bar">Sütun</option><option value="line">Çizgi</option></select></label>
          @for (c of asList(v['categories']); track $index; let i = $index) {
            <div class="row3"><input aria-label="Kategori" maxlength="200" [ngModel]="c" (ngModelChange)="setCategory(i, $event)">
              <input type="number" step="any" aria-label="Doğru değer" [ngModel]="asList(v['answer'])[i]" (ngModelChange)="setChartValue(i, $event)">
              <button type="button" class="ghost" (click)="removeCategory(i)" aria-label="Kaldır">✕</button></div>
          }
          <button type="button" (click)="addCategory()">Kategori ekle</button>
          <div class="grid"><label>Tolerans<input type="number" min="0" step="any" [ngModel]="v['tolerance']" (ngModelChange)="set('tolerance', $event)"></label>
            <label>Eksenin en büyük değeri<input type="number" min="0" step="any" [ngModel]="v['yMax']" (ngModelChange)="set('yMax', $event || undefined)"></label></div>
        </fieldset> }
      @case ('audio') {
        <fieldset><legend>Sesli yanıt</legend>
          <label>En uzun kayıt (saniye)<input type="number" min="5" max="600" [ngModel]="v['maxSeconds']" (ngModelChange)="set('maxSeconds', $event)"></label>
        </fieldset> }
      @case ('upload') {
        <fieldset><legend>Dosya yükleme</legend>
          <div class="types">@for (t of uploadTypes; track t[0]) {
            <label class="check"><input type="checkbox" [checked]="asList(v['accept']).includes(t[0])" (change)="toggleAccept(t[0])">{{ t[1] }}</label> }</div>
          <label>En büyük dosya (MB)<input type="number" min="1" max="200" [ngModel]="v['maxMegabytes']" (ngModelChange)="set('maxMegabytes', $event)"></label>
        </fieldset> }
      @default {
        <fieldset><legend>{{ label() }} (question/1 JSON)</legend>
          <p class="hint">Bu tür için form yok. Alanları JSON olarak yazın; kaydedince sunucu her alanı denetler ve eksikleri listeler.</p>
          <textarea rows="10" spellcheck="false" [ngModel]="json()" (ngModelChange)="setJson($event)" [attr.aria-invalid]="jsonError() ? 'true' : null"></textarea>
          @if (jsonError()) { <p role="alert">{{ jsonError() }}</p> }
        </fieldset> }
    }
    @if (hasRubric()) {
      <fieldset><legend>Dereceli puanlama anahtarı</legend>
          <p class="hint">Öğretmen bu ölçütlerle puanlar. Her ölçüt için en az iki düzey (puan ve açıklama).</p>
          @for (c of rubric(); track $index; let i = $index) {
            <div class="rubric"><label>Ölçüt<input [ngModel]="c.criterion" (ngModelChange)="setCriterion(i, $event)"></label>
              @for (l of c.levels; track $index; let j = $index) {
                <div class="level"><input type="number" min="0" max="100" aria-label="Puan" [ngModel]="l.points" (ngModelChange)="setLevel(i, j, 'points', $event)">
                  <input aria-label="Düzey açıklaması" [ngModel]="l.description" (ngModelChange)="setLevel(i, j, 'description', $event)"></div>
              }
              <button type="button" (click)="addLevel(i)">Düzey ekle</button><button type="button" class="ghost" (click)="removeCriterion(i)">Ölçütü kaldır</button></div>
          }
          <button type="button" (click)="addCriterion()">Ölçüt ekle</button>
      </fieldset>
    }
  </div>`,
  changeDetection: ChangeDetectionStrategy.Eager,
  styles: [`.ie fieldset{border:1px solid var(--ui-brand-soft);border-radius:.5rem;padding:.75rem;display:grid;gap:.5rem}
    .wide{grid-column:1/-1}.ie .grid{grid-template-columns:repeat(auto-fit,minmax(10rem,1fr))}.choice{display:grid;grid-template-columns:auto 1fr auto;gap:.5rem;align-items:start}
    label{display:grid;gap:.25rem}.radio,.check{display:flex;align-items:center;gap:.35rem;min-height:44px}
    input,select,textarea,button{font:inherit;border:1px solid var(--ui-brand);border-radius:.4rem;padding:.45rem;min-height:40px;box-sizing:border-box}
    textarea{width:100%;font-family:ui-monospace,monospace}button{cursor:pointer;background:transparent}.ghost{border-color:transparent}
    .two{display:grid;grid-template-columns:repeat(auto-fit,minmax(16rem,1fr));gap:.75rem}.tag{font-weight:600;min-width:1.5rem;padding-top:.6rem}
    .gap-row{display:grid;gap:.35rem;border-top:1px dashed var(--ui-brand-soft);padding-top:.5rem}.row3{display:grid;grid-template-columns:1fr 1fr auto;gap:.5rem}
    .order{grid-template-columns:auto 1fr auto}.moves{display:flex}.types{display:flex;flex-wrap:wrap;gap:0 1rem}.ce{font-size:1.2rem}
    table{border-collapse:collapse}th,td{border-bottom:1px solid var(--ui-brand-soft);padding:.25rem .5rem;text-align:left}
    .rubric{border-top:1px dashed var(--ui-brand-soft);padding-top:.5rem}.level{display:grid;grid-template-columns:6rem 1fr;gap:.5rem;margin:.25rem 0}
    .hint{color:var(--ui-text-muted);font-size:.9rem;margin:0}[role=alert]{color:var(--ui-danger)}`]
})
export class InteractionEditorComponent {
  readonly value = input.required<Interaction>();
  readonly resolve = input<AssetResolver>(() => Promise.reject());
  /** The gaps and hottext of the part's text (the stem of a one-part question, and the part's prompt). */
  readonly slots = input<{ gaps: string[]; hottext: { id: string; text?: string }[] }>({ gaps: [], hottext: [] });
  /** The question's parameter names: a numeric answer may then be a formula of them. */
  readonly parameters = input<string[]>([]);
  readonly isFormula = computed(() => { const a = this.value()['answer']; return !!a && typeof a === 'object'; });
  readonly formula = computed(() => ((this.value()['answer'] ?? {}) as { formula?: string }).formula ?? '');
  readonly imagePicker = input<(() => Promise<{ assetId: string; alt: string } | null>) | null>(null);
  readonly changed = output<Interaction>();
  readonly imageId = computed(() => ((this.value()['image'] as Record<string, string> | undefined) ?? {})['assetId'] ?? null);
  readonly imageAlt = computed(() => ((this.value()['image'] as Record<string, string> | undefined) ?? {})['alt'] ?? '');
  readonly regionList = computed(() => (this.value()['regions'] as Region[] | undefined) ?? []);
  readonly targetList = computed(() => (this.value()['targets'] as Target[] | undefined) ?? []);
  readonly uploadTypes = UPLOAD_TYPES;
  /** The server's expected kinds for each drawing type. */
  readonly plotKinds = ['point', 'line', 'segment', 'ray', 'circle', 'parabola', 'function'];
  readonly geometryKinds = ['point', 'segment', 'line', 'ray', 'circle', 'polygon', 'angle', 'midpoint', 'perpendicular', 'parallel'];
  readonly hasRubric = computed(() => ['essay', 'audio', 'upload'].includes(this.value().type));
  /** One row per gap in the text, with what the interaction already says about it. */
  readonly gapRows = computed(() => {
    const gaps = (this.value()['gaps'] as Record<string, unknown>[] | undefined) ?? [];
    return this.slots().gaps.map(id => ({ id, data: gaps.find(g => g['id'] === id) ?? {} as Record<string, unknown> }));
  });
  readonly expected = computed(() => (this.value()['expected'] as Record<string, unknown>[] | undefined) ?? []);
  readonly uid = Math.random().toString(36).slice(2, 8);
  readonly label = computed(() => INTERACTIONS.find(x => x.type === this.value().type)?.label ?? this.value().type);
  readonly json = computed(() => JSON.stringify(this.value(), null, 2));
  readonly correctList = computed(() => (this.value()['correct'] as string[] | undefined) ?? []);
  readonly acceptedText = computed(() => ((this.value()['accepted'] as string[] | undefined) ?? []).join('\n'));
  readonly rubric = computed(() => (this.value()['rubric'] as { criterion: string; levels: { points: number; description: string }[] }[] | undefined) ?? []);
  jsonError = () => this.error;
  private error = '';

  items(field: string) { return (this.value()[field] as Item[] | undefined) ?? []; }
  emit(patch: Record<string, unknown>) { this.changed.emit({ ...this.value(), ...patch }); }
  set(field: string, value: unknown) { this.emit({ [field]: value }); }
  setItem(field: string, index: number, content: JsonDoc) { this.emit({ [field]: this.items(field).map((x, i) => i === index ? { ...x, content } : x) }); }
  addItem(field: string, prefix?: string) {
    const list = this.items(field);
    const used = new Set(list.map(x => x.id));
    let next = list.length + 1;
    while (prefix && used.has(prefix + next)) next++;
    const id = prefix ? prefix + next : [...letters].find(l => !used.has(l))!;
    const added = [...list, { id, content: doc() }];
    this.emit(this.value().type === 'order' && field === 'items' ? { items: added, correctOrder: added.map(x => x.id) } : { [field]: added });
  }
  removeItem(field: string, index: number) {
    const removed = this.items(field)[index]?.id;
    const patch: Record<string, unknown> = { [field]: this.items(field).filter((_, i) => i !== index) };
    const v = this.value();
    if (v.type === 'order' && field === 'items') patch['correctOrder'] = (patch[field] as Item[]).map(x => x.id);
    if (v.type === 'match') patch['pairs'] = this.asList(v['pairs']).filter(p => (p as Record<string, string>)[field] !== removed);
    if (v.type === 'classify' && field === 'categories') {
      const map = { ...((v['correct'] as Record<string, string> | undefined) ?? {}) };
      for (const key of Object.keys(map)) if (map[key] === removed) delete map[key];
      patch['correct'] = map; this.emit(patch); return;
    }
    if (v.type === 'gapDrag' && field === 'tokens') {
      patch['gaps'] = this.asList(v['gaps']).map(g => (g as Record<string, unknown>)['correct'] === removed ? { ...(g as object), correct: null } : g);
      this.emit(patch); return;
    }
    const correct = v['correct'];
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
  str(field: string) { return (this.value()[field] as string | undefined) ?? ''; }
  asList(value: unknown): unknown[] { return Array.isArray(value) ? value : []; }
  lines(value: unknown) { return this.asList(value).join('\n'); }
  toLines(text: string) { return text.split('\n').map(x => x.trim()).filter(Boolean); }
  plain(doc: unknown): string {
    const walk = (n: unknown): string => !n || typeof n !== 'object' ? '' : ((n as { text?: string }).text ?? '') + ((n as { content?: unknown[] }).content ?? []).map(walk).join(' ');
    const text = walk(doc).trim(); return text.length > 40 ? text.slice(0, 40) + '…' : text || '(boş)';
  }
  ce(formula: string): JsonDoc { return { type: 'doc', content: [{ type: 'paragraph', content: [{ type: 'inlineMath', attrs: { latex: `\\ce{${formula}}` } }] }] }; }

  /** Writes one gap's fields; gaps no longer in the text are dropped so the server sees only the ones it can find. */
  setGap(id: string, patch: Record<string, unknown>) {
    const gaps = ((this.value()['gaps'] as Record<string, unknown>[] | undefined) ?? []).filter(g => this.slots().gaps.includes(g['id'] as string));
    const at = gaps.findIndex(g => g['id'] === id);
    this.set('gaps', at < 0 ? [...gaps, { id, ...patch }] : gaps.map((g, i) => i === at ? { ...g, ...patch } : g));
  }

  paired(left: string, right: string) { return this.asList(this.value()['pairs']).some(p => (p as Record<string, string>)['left'] === left && (p as Record<string, string>)['right'] === right); }
  togglePair(left: string, right: string) {
    let pairs = this.asList(this.value()['pairs']) as { left: string; right: string }[];
    if (this.paired(left, right)) pairs = pairs.filter(p => !(p.left === left && p.right === right));
    else pairs = [...(this.value()['oneToMany'] ? pairs : pairs.filter(p => p.left !== left)), { left, right }];
    this.set('pairs', pairs);
  }

  mapValue(id: string) { return ((this.value()['correct'] as Record<string, string> | undefined) ?? {})[id] ?? null; }
  setMap(id: string, value: string | null) {
    const map = { ...((this.value()['correct'] as Record<string, string> | undefined) ?? {}) };
    if (value === null) delete map[id]; else map[id] = value;
    this.set('correct', map);
  }

  /** Order items are written in their correct order, so moving one also rewrites the correct order. */
  move(index: number, by: number) {
    const list = [...this.items('items')]; const [moved] = list.splice(index, 1); list.splice(index + by, 0, moved);
    this.emit({ items: list, correctOrder: list.map(x => x.id) });
  }

  setExpected(index: number, patch: Record<string, unknown>) { this.set('expected', this.expected().map((e, i) => i === index ? { ...e, ...patch } : e)); }
  addExpected(entry: Record<string, unknown>) { this.set('expected', [...this.expected(), entry]); }
  removeExpected(index: number) { this.set('expected', this.expected().filter((_, i) => i !== index)); }

  setCategory(index: number, name: string) { this.set('categories', this.asList(this.value()['categories']).map((c, i) => i === index ? name : c)); }
  setChartValue(index: number, value: number) {
    const answer = [...this.asList(this.value()['answer'])]; while (answer.length < this.asList(this.value()['categories']).length) answer.push(null);
    answer[index] = value; this.set('answer', answer);
  }
  addCategory() { this.emit({ categories: [...this.asList(this.value()['categories']), ''], answer: [...this.asList(this.value()['answer']), null] }); }
  removeCategory(index: number) {
    this.emit({ categories: this.asList(this.value()['categories']).filter((_, i) => i !== index), answer: this.asList(this.value()['answer']).filter((_, i) => i !== index) });
  }
  toggleAccept(type: string) {
    const list = this.asList(this.value()['accept']) as string[];
    this.set('accept', list.includes(type) ? list.filter(x => x !== type) : [...list, type]);
  }

  async chooseImage() {
    const picked = await this.imagePicker()?.();
    if (picked) this.set('image', { assetId: picked.assetId, alt: picked.alt });
  }

  private nextId(prefix: string, used: string[]) { let n = used.length + 1; while (used.includes(prefix + n)) n++; return prefix + n; }
  addRegion(coords: number[]) {
    const list = this.regionList();
    this.set('regions', [...list, { id: this.nextId('b', list.map(r => r.id)), shape: 'rect', coords }]);
  }
  setRegion(index: number, text: string) {
    const coords = text.split(',').map(x => Number(x.trim()));
    if (coords.length !== 4 || coords.some(x => !Number.isFinite(x) || x < 0 || x > 1)) return;
    this.set('regions', this.regionList().map((r, i) => i === index ? { ...r, coords } : r));
  }
  removeRegion(index: number) {
    const id = this.regionList()[index]?.id;
    this.emit({ regions: this.regionList().filter((_, i) => i !== index), correct: this.correctList().filter(x => x !== id) });
  }
  setLabelMode(mode: string) {
    const targets = this.targetList().map(t => ({ id: t.id, x: t.x, y: t.y }));
    this.emit({ mode, targets, tokens: mode === 'drag' ? (this.value()['tokens'] ?? [{ id: 't1', content: doc() }]) : undefined });
  }
  addTarget(at: { x: number; y: number }) {
    const list = this.targetList();
    this.set('targets', [...list, { id: this.nextId('e', list.map(t => t.id)), ...at }]);
  }
  setTarget(index: number, patch: Record<string, unknown>) { this.set('targets', this.targetList().map((t, i) => i === index ? { ...t, ...patch } : t)); }
  removeTarget(index: number) { this.set('targets', this.targetList().filter((_, i) => i !== index)); }

  setJson(text: string) {
    try {
      const parsed = JSON.parse(text);
      if (!parsed || typeof parsed !== 'object' || parsed.type !== this.value().type) { this.error = `Nesne olmalı ve "type": "${this.value().type}" taşımalı.`; return; }
      this.error = ''; this.changed.emit(parsed);
    } catch { this.error = 'Geçerli bir JSON değil.'; }
  }
}
