import { Component, DestroyRef, ElementRef, OnInit, computed, inject, signal, viewChild, ChangeDetectionStrategy } from '@angular/core';
import { DatePipe } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { firstValueFrom } from 'rxjs';
import { BodyIssue, Classification, ContentItem, ContentMe, ContentItemRow, ContentStatus, ContentStudioService, ItemAction, ItemDiscrimination, ItemStatistic, JsonDoc, STATUS_LABELS, emptyClassification } from './content-studio.service';
import { RichTextComponent, RichViewComponent, slotsOf } from './rich-text';
import { INTERACTIONS, Interaction, InteractionEditorComponent, newInteraction, slotKind } from './interaction-editor';
import { ClassificationPickerComponent } from './classification-picker';
import { QuestionPreviewComponent } from './question-preview';
import { AssessmentEditorComponent } from './assessment-editor';
import { MediaEditorComponent } from './media-editor';
import { LessonEditorComponent } from './lesson-editor';
import { ActivityEditorComponent } from './activity-editor';
import { GameEditorComponent } from './game-editor';
import { STUDIO_STYLES, askText, downloadBlob, problemIssues, problemText } from './studio-ui';

type Part = { id: string; points: number; prompt?: JsonDoc; interaction: Interaction };
type Parameter = { name: string; min: number; max: number; step: number };
type QuestionBody = { stem: JsonDoc; parts: Part[]; solution?: JsonDoc; hint?: JsonDoc; stimulus?: { contentId: string; versionNo: number };
  parameters?: Parameter[] } & Record<string, unknown>;
type Tab = 'question' | 'classification' | 'details' | 'history' | 'stats';

/**
 * ADR-002 F1: the question editor. Decisions of 07.12.2026: changes are saved only with "Kaydet" and are kept in the
 * browser until then (a reload offers them back); the preview pane can be closed; the review actions follow the user's roles.
 */
@Component({
  selector: 'app-content-editor', standalone: true,
  imports: [FormsModule, RouterLink, DatePipe, RichTextComponent, RichViewComponent, InteractionEditorComponent, ClassificationPickerComponent, QuestionPreviewComponent, AssessmentEditorComponent, MediaEditorComponent, LessonEditorComponent, ActivityEditorComponent, GameEditorComponent],
  template: `<section class="studio" aria-labelledby="editor-title">
    @if (item(); as it) {
      <header class="row">
        <div><a routerLink="/dashboard/icerik" class="muted">← İçerik Stüdyosu</a>
          <h2 id="editor-title">{{ it.title }}</h2>
          <p class="muted">Sürüm {{ it.working.version.versionNo }} · <span [class]="'badge ' + status()">{{ statusLabel(status()) }}</span>
            @if (it.publishedVersionNo) { · yayındaki sürüm {{ it.publishedVersionNo }} }
            @if (dirty()) { · <strong>kaydedilmemiş değişiklik var</strong> }</p></div>
        <span class="spacer"></span>
        <button type="button" (click)="showPreview.set(!showPreview())" [attr.aria-pressed]="showPreview()">{{ showPreview() ? 'Önizlemeyi kapat' : 'Önizlemeyi aç' }}</button>
        @if (editable()) { <button type="button" class="primary" (click)="save()" [disabled]="busy() || !dirty()">Kaydet</button> }
      </header>

      @if (restorable(); as r) {
        <div class="card notice" role="status">Bu soruda {{ r.savedAt | date: 'dd.MM.yyyy HH:mm' }} tarihinden kalan kaydedilmemiş değişiklikler var.
          <button type="button" class="primary" (click)="restore()">Geri yükle</button><button type="button" (click)="discard()">Yok say</button></div>
      }
      @if (message()) { <p role="status" class="ok">{{ message() }}</p> }
      @if (error()) { <div role="alert"><p>{{ error() }}</p>
        @if (issues().length) { <ul class="issues">@for (i of issues(); track $index) { <li><code>{{ i.path }}</code> {{ i.message }}</li> }</ul> }</div> }

      <nav class="tabs" role="tablist" aria-label="Düzenleyici bölümleri">
        @for (t of tabs; track t[0]) { <button type="button" role="tab" [attr.aria-selected]="tab() === t[0]" [class.on]="tab() === t[0]" (click)="tab.set(t[0])">{{ t[1] }}</button> }
      </nav>

      @switch (tab()) {
        @case ('question') {
          <div class="split" [class.single]="!showPreview()">
            <div class="studio" [attr.inert]="editable() ? null : ''">
              @if (!editable()) { <p class="muted">Bu sürüm {{ statusLabel(status()) }} durumunda; düzenlemek için {{ status() === 'Published' || status() === 'Approved' ? 'yeni taslak açın' : 'incelemeden geri gönderilmesini bekleyin' }}.</p> }
              @if (question(); as q) {
                <div class="card"><h3>Soru kökü</h3>
                  <app-rich-text label="Soru kökü" [value]="q.stem" [resolve]="resolver" [imagePicker]="picker" [slotTools]="q.parts.length === 1 ? kindOf(q.parts[0]) : null" (changed)="patch({ stem: $event })" /></div>
                <div class="card"><div class="row"><h3>Ortak metin (bağlam)</h3><span class="spacer"></span>
                    @if (q.stimulus) { <button type="button" (click)="patch({ stimulus: undefined })">Bağlantıyı kaldır</button> }
                    <button type="button" (click)="findStimuli()">{{ q.stimulus ? 'Değiştir' : 'Bağla' }}</button></div>
                  @if (q.stimulus) { <p>Bağlı: <strong>{{ stimulusTitle() ?? 'ortak metin' }}</strong>, sürüm {{ q.stimulus.versionNo }}</p> }
                  @else { <p class="muted">Bu soru birden çok sorunun birlikte okuduğu bir metne bağlı değil.</p> }
                  @if (stimuli(); as list) {
                    <label>Yayımlanmış ortak metinlerde ara<input type="search" [(ngModel)]="stimulusSearch" (ngModelChange)="findStimuli()"></label>
                    <ul class="pick">@for (x of list; track x.id) {
                      <li><button type="button" (click)="linkStimulus(x.id, x.title, x.publishedVersionNo!)">{{ x.title }} <small>sürüm {{ x.publishedVersionNo }}</small></button></li>
                    } @empty { <li class="muted">Yayımlanmış ortak metin bulunamadı.</li> }</ul>
                  }
                </div>
                <details class="card" [open]="(q.parameters ?? []).length > 0"><summary><strong>Parametreler</strong> <small>(her öğrenciye farklı sayılar)</small></summary>
                  <p class="muted">Metinde parametreyi <code>{{ '{' }}a{{ '}' }}</code> biçiminde yazın; sayısal yanıtta formül kullanın (ör. <code>a*b</code>).</p>
                  @for (prm of q.parameters ?? []; track $index; let i = $index) {
                    <div class="params"><input aria-label="Ad" maxlength="10" [ngModel]="prm.name" (ngModelChange)="setParameter(i, { name: $event })">
                      <input type="number" step="any" aria-label="En küçük" [ngModel]="prm.min" (ngModelChange)="setParameter(i, { min: $event })">
                      <input type="number" step="any" aria-label="En büyük" [ngModel]="prm.max" (ngModelChange)="setParameter(i, { max: $event })">
                      <input type="number" step="any" min="0" aria-label="Adım" [ngModel]="prm.step" (ngModelChange)="setParameter(i, { step: $event })">
                      <button type="button" (click)="removeParameter(i)" [attr.aria-label]="prm.name + ' parametresini kaldır'">✕</button></div>
                  }
                  <button type="button" (click)="addParameter()" [disabled]="(q.parameters ?? []).length >= 10">Parametre ekle</button>
                </details>
                @for (p of q.parts; track p.id; let n = $index) {
                  <div class="card">
                    <div class="row"><h3>{{ q.parts.length > 1 ? (n + 1) + '. bölüm' : 'Yanıt' }}</h3><span class="spacer"></span>
                      <label>Yanıt türü<select [ngModel]="p.interaction.type" (ngModelChange)="changeType(n, $event)">
                        @for (i of interactions; track i.type) { <option [value]="i.type">{{ i.label }}</option> }</select></label>
                      <label>Puan<input type="number" min="0.5" max="100" step="0.5" [ngModel]="p.points" (ngModelChange)="setPart(n, { points: $event })"></label>
                      @if (q.parts.length > 1) { <button type="button" (click)="removePart(n)">Bölümü kaldır</button> }
                    </div>
                    @if (q.parts.length > 1) {
                      <app-rich-text [label]="(n + 1) + '. bölümün sorusu'" [compact]="true" [value]="p.prompt" [resolve]="resolver" [slotTools]="kindOf(p)" (changed)="setPart(n, { prompt: $event })" />
                    }
                    <app-interaction-editor [value]="p.interaction" [resolve]="resolver" [slots]="slotsFor(q, n)" [parameters]="parameterNames()" [imagePicker]="picker" (changed)="setPart(n, { interaction: $event })" />
                  </div>
                }
                <div class="row"><button type="button" (click)="addPart()" [disabled]="q.parts.length >= 10">Bölüm ekle (çok bölümlü soru)</button></div>
                <div class="card"><h3>Çözüm</h3>
                  <app-rich-text label="Çözüm" [value]="q.solution" [resolve]="resolver" [imagePicker]="picker" (changed)="patch({ solution: $event })" /></div>
                <div class="card"><h3>İpucu <small>(isteğe bağlı)</small></h3>
                  <app-rich-text label="İpucu" [compact]="true" [value]="q.hint" [resolve]="resolver" (changed)="patch({ hint: $event })" /></div>
              } @else if ((it.type === 'Video' || it.type === 'Audio' || it.type === 'Document') && body()) {
                <app-media-editor [kind]="$any(it.type)" [value]="$any(body())" [libraryId]="it.libraryId" [resolve]="resolver" (changed)="edit($any($event))" />
              } @else if ((it.type === 'Html5Activity' || it.type === 'H5P') && body()) {
                <app-activity-editor [kind]="it.type === 'H5P' ? 'H5P' : 'Html5'" [value]="$any(body())" [libraryId]="it.libraryId" [resolve]="resolver" (changed)="edit($any($event))" />
              } @else if (it.type === 'Game' && body()) {
                <app-game-editor [value]="$any(body())" [resolve]="resolver" (changed)="edit($any($event))" />
              } @else if (it.type === 'Lesson' && body()) {
                <app-lesson-editor [value]="$any(body())" [resolve]="resolver" [knownTitles]="formTitles()" (changed)="edit($any($event))" />
              } @else if (it.type === 'AssessmentForm' && body()) {
                <app-assessment-editor [value]="$any(body())" [libraryId]="it.libraryId" [resolve]="resolver" [knownTitles]="formTitles()" (changed)="edit($any($event))" />
              } @else if (it.type === 'Stimulus' && body()) {
                <div class="card"><h3>Ortak metin</h3>
                  <app-rich-text label="Ortak metin" [value]="$any(body()!['content'])" [resolve]="resolver" [imagePicker]="picker" (changed)="patch({ content: $event })" />
                  <label class="check"><input type="checkbox" [checked]="!!body()!['lineNumbers']" (change)="patch({ lineNumbers: $any($event.target).checked })">Satır numaralarını göster (metne satırla atıf yapan sorular için)</label>
                </div>
              } @else {
                <div class="card"><h3>İçerik (JSON)</h3><p class="muted">Bu içerik türünün düzenleyicisi sonraki adımda geliyor.</p>
                  <textarea rows="16" spellcheck="false" [ngModel]="rawJson()" (ngModelChange)="setRaw($event)"></textarea></div>
              }
            </div>
            @if (showPreview()) {
              <aside class="card preview" aria-label="Önizleme">
                <div class="row"><h3>Öğrenci önizlemesi</h3><span class="spacer"></span>
                  <label class="check"><input type="checkbox" [checked]="previewAnswers()" (change)="previewAnswers.set($any($event.target).checked)">Yanıtları göster</label></div>
                @if (['Video', 'Audio', 'Document', 'Lesson', 'Html5Activity', 'H5P', 'Game'].includes(it.type)) {
                  <p class="muted">Bu türün önizlemesi düzenleyicinin içinde (oynatıcı, PDF görüntüleyici, korumalı çerçeve, oyun).</p>
                } @else if (it.type === 'AssessmentForm') {
                  <p>{{ formSummary() }}</p>
                  <p class="muted">Kitapçık kaydedilmiş sürümden basılır; önce kaydedin.</p>
                  <div class="row"><a class="button" [routerLink]="['/dashboard/icerik', it.id, 'yazdir']">Kitapçığı yazdır / PDF</a>
                    <a class="button" [routerLink]="['/dashboard/icerik', it.id, 'yazdir']" [queryParams]="{ anahtar: 1 }">Cevap anahtarıyla</a></div>
                } @else if (it.type === 'Stimulus') { <app-rich-view [doc]="$safeNavigationMigration($any(body())?.['content'])" [resolve]="resolver" [class.numbered]="!!$any(body())?.['lineNumbers']" /> }
                @else {
                  @if (stimulusDoc(); as sd) { <div class="stimulus"><app-rich-view [doc]="sd" [resolve]="resolver" /></div> }
                  <app-question-preview [value]="body()" [answers]="previewAnswers()" [resolve]="resolver" />
                }
              </aside>
            }
          </div>
        }
        @case ('classification') {
          <app-classification-picker [value]="classification()" (changed)="classification.set($event); classificationDirty.set(true)" />
          @if (it.classification.curriculumUnavailable) { <p class="muted">Müfredat servisine ulaşılamadı; ders, konu ve kazanım adları şu an gösterilemiyor.</p> }
          @if (me()?.canAuthor) { <div class="row"><span class="spacer"></span>
            <button type="button" class="primary" (click)="saveClassification()" [disabled]="busy() || !classificationDirty()">Sınıflandırmayı kaydet</button></div> }
        }
        @case ('details') {
          <form class="card studio" (ngSubmit)="saveDetails()">
            <label>Başlık<input name="title" required maxlength="200" [(ngModel)]="details.title"></label>
            <label>Kaynak<select name="kind" [(ngModel)]="details.sourceKind"><option value="Original">Özgün (eduivme ekibi yazdı)</option><option value="External">Dış kaynak</option></select></label>
            @if (details.sourceKind === 'External') {
              <label>Kaynak bağlantısı<input name="url" type="url" maxlength="500" [(ngModel)]="details.sourceUrl"></label>
              <label>Lisans<input name="license" maxlength="100" [(ngModel)]="details.license" placeholder="Örn. CC BY 4.0"></label>
              <p class="muted">Dış kaynaklı içerik, kaynak bağlantısı ve lisans yazılmadan yayımlanamaz.</p>
            }
            @if (me()?.canAuthor) { <div class="row"><span class="spacer"></span><button type="submit" class="primary" [disabled]="busy()">Bilgileri kaydet</button></div> }
          </form>
          @if (it.type === 'Question') {
            <div class="card row"><span>Başka bir sisteme (QTI 3.0 destekleyen ölçme sistemleri) aktarmak için:</span><span class="spacer"></span>
              <button type="button" (click)="downloadQti()">QTI 3.0 paketi indir</button></div>
          }
        }
        @case ('stats') {
          <div class="card">
            <p class="muted">Öğrenme servisinin puanlattığı yanıtlardan: güçlük indeksi (p) doğru yanıt payıdır (0 zor, 1 kolay); 0,3–0,8 arası çoğu sınav için uygundur.
              Şık dağılımı çeldiricilerin işe yarayıp yaramadığını gösterir.</p>
            @for (st of stats(); track st.versionNo) {
              <h3>Sürüm {{ st.versionNo }}</h3>
              <p>{{ st.attempts }} yanıt · p = {{ st.difficulty ?? '—' }} · tam doğru {{ st.correctCount }}{{ st.manualCount ? ' · elle puanlanacak ' + st.manualCount : '' }}{{ st.meanSeconds ? ' · ort. ' + st.meanSeconds + ' sn' : '' }}</p>
              @if (choiceRows(st).length) {
                <table><thead><tr><th scope="col">Şık</th><th scope="col">Seçilme</th><th scope="col"></th></tr></thead><tbody>
                  @for (c of choiceRows(st); track c.key) { <tr><td>{{ c.key }}</td><td class="num">{{ c.count }} (%{{ c.share }})</td>
                    <td><span class="bar" [style.width.%]="c.share" aria-hidden="true"></span></td></tr> }
                </tbody></table>
              }
            } @empty { <p>Henüz yanıt yok. Soru yayımlanıp öğrencilere gittiğinde istatistik burada görünür.</p> }
            @if (discrimination(); as d) {
              <h3>Ayırt edicilik (maxöğren)</h3>
              <p data-testid="discrimination">@if (d.index !== null) { D = {{ trNum(d.index) }}: {{ d.label }}. Başarılı %27'lik grupta doğru payı {{ trNum(d.upper!) }}, zayıf grupta {{ trNum(d.lower!) }} ({{ d.answered }} yanıt). }
                @else { {{ d.label }} ({{ d.answered }} yanıt). }</p>
              <p class="muted">D, testte başarılı öğrencilerin bu soruyu zayıflardan ne kadar daha çok doğru yaptığını gösterir: 0,40 ve üstü çok iyi, 0,20 altı gözden geçirilmeli.</p>
            }
          </div>
        }
        @case ('history') {
          <div class="card"><table><thead><tr><th scope="col">Sürüm</th><th scope="col">Durum</th><th scope="col">Oluşturuldu</th><th scope="col">İncelemeye gönderildi</th>
            <th scope="col">İncelendi</th><th scope="col">Yayımlandı</th><th scope="col">İnceleme notu</th></tr></thead><tbody>
            @for (v of it.versions; track v.versionNo) { <tr><td class="num">{{ v.versionNo }}</td><td><span [class]="'badge ' + v.status">{{ statusLabel(v.status) }}</span></td>
              <td class="num">{{ v.createdAt | date: 'dd.MM.yyyy HH:mm' }}</td><td class="num">{{ v.submittedAt ? (v.submittedAt | date: 'dd.MM.yyyy HH:mm') : '—' }}</td>
              <td class="num">{{ v.reviewedAt ? (v.reviewedAt | date: 'dd.MM.yyyy HH:mm') : '—' }}</td><td class="num">{{ v.publishedAt ? (v.publishedAt | date: 'dd.MM.yyyy HH:mm') : '—' }}</td>
              <td>{{ v.reviewNote ?? '' }}</td></tr> }
          </tbody></table></div>
        }
      }

      <footer class="card review" aria-label="İnceleme ve yayın">
        @if (it.working.version.reviewNote && status() === 'Draft') { <p><strong>İnceleyicinin notu:</strong> {{ it.working.version.reviewNote }}</p> }
        @if (it.reviewIssues.length && status() === 'Draft') {
          <details class="todo"><summary><span class="todo-count">{{ it.reviewIssues.length }}</span> İncelemeye göndermeden önce tamamlanacak
            <span class="muted">(görmek için açın)</span></summary>
            <ul class="todo-list">@for (i of it.reviewIssues; track $index) { <li [title]="i.path">{{ i.message }}</li> }</ul></details>
        }
        @if (needsNote()) { <label>İnceleme notu{{ noteRequired() ? ' (geri gönderirken zorunlu, en az 5 karakter)' : ' (isteğe bağlı)' }}
          <textarea rows="2" maxlength="2000" [(ngModel)]="note"></textarea></label> }
        <div class="row"><span class="spacer"></span>
          @for (a of actions(); track a.action) {
            <button type="button" [class.primary]="a.primary" (click)="act(a.action)" [disabled]="busy() || dirty() || (a.action === 'request-changes' && note.trim().length < 5)"
              [title]="dirty() ? 'Önce değişiklikleri kaydedin' : ''">{{ a.label }}</button>
          } @empty { <span class="muted">Bu durumda sizin yapabileceğiniz bir işlem yok.</span> }
        </div>
      </footer>
    } @else if (error()) { <p role="alert">{{ error() }}</p> } @else { <p role="status">Yükleniyor…</p> }
    <input #file type="file" hidden accept="image/png,image/jpeg,image/gif,image/webp" (change)="picked($event)">
  </section>`,
  changeDetection: ChangeDetectionStrategy.Eager,
  styles: [STUDIO_STYLES + `
    .tabs{display:flex;gap:.25rem;border-bottom:1px solid var(--ui-brand-soft);overflow-x:auto}
    .tabs button{border:0;border-bottom:3px solid transparent;border-radius:0}.tabs button.on{border-bottom-color:var(--ui-brand);font-weight:600}
    .split{display:grid;grid-template-columns:minmax(0,1fr) minmax(0,1fr);gap:1rem;align-items:start}.split.single{grid-template-columns:minmax(0,1fr)}
    .preview{position:sticky;top:1rem;max-height:calc(100vh - 2rem);overflow:auto}
    @media (max-width: 1100px){.split{grid-template-columns:minmax(0,1fr)}.preview{position:static;max-height:none}}
    .notice{display:flex;flex-wrap:wrap;gap:.5rem;align-items:center}.review{position:sticky;bottom:.75rem;z-index:2;display:grid;gap:.6rem;box-shadow:var(--ds-shadow-hover,var(--ui-shadow-md))}
    .todo summary{display:flex;align-items:center;gap:.5rem;min-height:40px;font-weight:600;list-style:none}.todo summary::-webkit-details-marker{display:none}
    .todo summary::after{content:'▾';margin-left:auto;color:var(--ds-muted);transition:transform .15s ease}.todo[open] summary::after{transform:rotate(180deg)}
    .todo-count{display:inline-grid;place-items:center;min-width:1.6rem;height:1.6rem;padding:0 .4rem;border-radius:999px;background:var(--ds-warning-soft);color:var(--ds-warning);font-weight:700;font-variant-numeric:tabular-nums}
    .todo-list{margin:.4rem 0 0;padding-left:1.2rem;max-height:9.5rem;overflow:auto;display:grid;gap:.2rem;font-size:.9rem}
    .tabs{gap:.35rem;border-bottom:0;padding:.3rem;border-radius:12px;background:var(--ds-soft,var(--ui-surface-muted));width:max-content;max-width:100%}
    .tabs button{min-height:40px;border:0;border-radius:9px;background:transparent;font-weight:500}.tabs button:hover:not(:disabled){transform:none;box-shadow:none;background:color-mix(in srgb,var(--ds-surface) 60%,transparent)}
    .tabs button.on{background:var(--ds-surface);box-shadow:var(--ds-shadow);font-weight:700}
    [inert]{opacity:.7}.bar{display:inline-block;height:.6rem;background:var(--ui-brand);border-radius:.2rem}.pick{list-style:none;padding:0;display:grid;gap:.25rem;max-height:14rem;overflow:auto}.pick button{width:100%;justify-content:flex-start}
    .params{display:grid;grid-template-columns:6rem repeat(3,minmax(0,1fr)) auto;gap:.4rem;margin:.25rem 0}
    .stimulus{border-left:3px solid var(--ui-brand-soft);padding-left:.75rem;margin-bottom:.75rem}
    .numbered .rv{counter-reset:line}.numbered .rv>p{counter-increment:line;position:relative;padding-left:2.2rem}
    .numbered .rv>p::before{content:counter(line);position:absolute;left:0;width:1.8rem;text-align:right;color:var(--ui-text-muted);font-size:.8rem}`]
})
export class ContentEditorPage implements OnInit {
  private readonly studio = inject(ContentStudioService);
  private readonly route = inject(ActivatedRoute);
  private readonly destroy = inject(DestroyRef);
  private readonly fileInput = viewChild<ElementRef<HTMLInputElement>>('file');
  readonly me = signal<ContentMe | null>(null);
  readonly item = signal<ContentItem | null>(null);
  readonly body = signal<Record<string, unknown> | null>(null);
  readonly classification = signal<Classification>(emptyClassification());
  readonly classificationDirty = signal(false);
  readonly dirty = signal(false);
  readonly busy = signal(false);
  readonly error = signal('');
  readonly message = signal('');
  readonly issues = signal<BodyIssue[]>([]);
  readonly showPreview = signal(true);
  readonly previewAnswers = signal(false);
  readonly tab = signal<Tab>('question');
  readonly restorable = signal<{ revision: number; body: unknown; savedAt: string } | null>(null);
  readonly interactions = INTERACTIONS;
  readonly tabs: [Tab, string][] = [['question', 'Soru'], ['classification', 'Sınıflandırma'], ['details', 'Bilgiler'], ['history', 'Sürümler'], ['stats', 'İstatistik']];
  details = { title: '', sourceKind: 'Original', sourceUrl: '' as string | null, license: '' as string | null };
  note = '';
  private id = '';
  private readonly assetUrls = new Map<string, Promise<string>>();
  private pick?: (file: File | null) => void;

  readonly status = computed<ContentStatus>(() => this.item()?.working.version.status ?? 'Draft');
  readonly editable = computed(() => !!this.me()?.canAuthor && this.status() === 'Draft' && !this.item()?.isRetired);
  readonly question = computed(() => {
    const b = this.body();
    return this.item()?.type === 'Question' && b && Array.isArray(b['parts']) ? b as unknown as QuestionBody : null;
  });
  readonly stimuli = signal<ContentItemRow[] | null>(null);
  readonly stimulusTitle = signal<string | null>(null);
  readonly stimulusDoc = signal<unknown>(null);
  readonly parameterNames = computed(() => (this.question()?.parameters ?? []).map(p => p.name).filter(Boolean));
  readonly formTitles = signal<Record<string, string>>({});
  readonly stats = signal<ItemStatistic[]>([]);
  readonly discrimination = signal<ItemDiscrimination | null>(null);
  trNum(value: number): string { return value.toLocaleString('tr-TR', { maximumFractionDigits: 2 }); }
  readonly formSummary = computed(() => {
    const b = this.body() as { sections?: { items?: unknown[] }[]; timeLimitMinutes?: number } | null;
    const sections = b?.sections ?? []; const count = sections.reduce((n, s) => n + (s.items?.length ?? 0), 0);
    return `${sections.length} bölüm, ${count} soru${b?.timeLimitMinutes ? ', ' + b.timeLimitMinutes + ' dakika' : ''}.`;
  });
  stimulusSearch = '';
  private stimulusLoaded = '';
  readonly rawJson = computed(() => JSON.stringify(this.body(), null, 2));
  readonly needsNote = computed(() => this.status() === 'InReview' && !!this.me()?.canReview);
  readonly noteRequired = computed(() => this.needsNote());
  readonly actions = computed(() => {
    const me = this.me(); const s = this.status(); const it = this.item();
    if (!me || !it || it.isRetired) return [];
    const list: { action: ItemAction; label: string; primary?: boolean }[] = [];
    if (s === 'Draft' && me.canAuthor) list.push({ action: 'submit', label: 'İncelemeye gönder', primary: true });
    if (s === 'InReview' && me.canReview) list.push({ action: 'request-changes', label: 'Düzeltmeye geri gönder' }, { action: 'approve', label: 'Onayla', primary: true });
    if (s === 'Approved' && me.canPublish) list.push({ action: 'publish', label: 'Yayımla', primary: true });
    if ((s === 'Published' || s === 'Approved') && me.canAuthor) list.push({ action: 'new-draft', label: 'Yeni taslak aç' });
    if (it.publishedVersionNo && me.canPublish) list.push({ action: 'retire', label: 'Yayından kaldır' });
    return list;
  });

  /** Images in the editor and preview: fetched once with the session's token and shown through object URLs. */
  readonly resolver = (assetId: string) => {
    let url = this.assetUrls.get(assetId);
    if (!url) { url = firstValueFrom(this.studio.assetUrl(assetId)); this.assetUrls.set(assetId, url); url.catch(() => this.assetUrls.delete(assetId)); }
    return url;
  };

  /** The image button: choose a file, upload it to the item's library, write its alternative text. */
  readonly picker = async () => {
    const file = await new Promise<File | null>(resolve => { this.pick = resolve; const input = this.fileInput()?.nativeElement; if (input) { input.value = ''; input.click(); } });
    const it = this.item();
    if (!file || !it) return null;
    const alt = await askText({ title: 'Görselin açıklaması', image: file, label: 'Alternatif metin',
      hint: 'Görme engelli öğrencilerin ekran okuyucusu bu metni okur. Görselin ne gösterdiğini kısa ve açık yazın.',
      placeholder: 'ör. Bir üçgenin iç açıları: 50°, 60° ve 70°', required: 'Alternatif metin zorunludur; görseli tarif eden kısa bir cümle yazın.' });
    if (!alt) return null;
    try {
      this.busy.set(true);
      const asset = await firstValueFrom(this.studio.upload(it.libraryId, file));
      return { assetId: asset.id, alt };
    } catch (e) { this.error.set(problemText(e, 'Görsel yüklenemedi.')); return null; } finally { this.busy.set(false); }
  };

  ngOnInit() {
    this.studio.me().pipe(takeUntilDestroyed(this.destroy)).subscribe({ next: x => this.me.set(x), error: () => undefined });
    this.route.paramMap.pipe(takeUntilDestroyed(this.destroy)).subscribe(p => { this.id = p.get('id') ?? ''; this.load(); });
  }

  statusLabel(s: ContentStatus) { return STATUS_LABELS[s] ?? s; }

  picked(event: Event) { const file = (event.target as HTMLInputElement).files?.[0] ?? null; this.pick?.(file); this.pick = undefined; }

  patch(change: Partial<QuestionBody>) { this.edit({ ...(this.body() ?? {}), ...change }); }
  setPart(index: number, change: Partial<Part>) {
    const q = this.question(); if (!q) return;
    this.patch({ parts: q.parts.map((p, i) => i === index ? { ...p, ...change } : p) });
  }
  changeType(index: number, type: string) {
    const q = this.question(); if (!q || q.parts[index].interaction.type === type) return;
    if (!window.confirm('Yanıt türü değişince bu bölümün şıkları ve doğru yanıtı silinir. Devam edilsin mi?')) return;
    this.setPart(index, { interaction: newInteraction(type) });
  }
  addPart() {
    const q = this.question(); if (!q) return;
    const used = new Set(q.parts.map(p => p.id)); let n = q.parts.length + 1; while (used.has('p' + n)) n++;
    this.patch({ parts: [...q.parts, { id: 'p' + n, points: 1, interaction: newInteraction('single') }] });
  }
  removePart(index: number) {
    const q = this.question(); if (!q || !window.confirm('Bu bölüm silinsin mi?')) return;
    this.patch({ parts: q.parts.filter((_, i) => i !== index) });
  }
  /** The published shared texts an author can link (their published version is the one the question reads). */
  findStimuli() {
    this.studio.items({ type: 'Stimulus', status: 'Published', search: this.stimulusSearch.trim() || null, pageSize: 20 }).pipe(takeUntilDestroyed(this.destroy))
      .subscribe({ next: page => this.stimuli.set(page.items.filter(x => x.publishedVersionNo)), error: e => this.error.set(problemText(e)) });
  }
  linkStimulus(id: string, title: string, versionNo: number) {
    this.patch({ stimulus: { contentId: id, versionNo } }); this.stimulusTitle.set(title); this.stimuli.set(null); this.loadStimulus();
  }
  /** The linked text for the preview, read once per link. */
  private loadStimulus() {
    const link = this.question()?.stimulus;
    const key = link ? `${link.contentId}/${link.versionNo}` : '';
    if (key === this.stimulusLoaded) return;
    this.stimulusLoaded = key; this.stimulusDoc.set(null);
    if (!link) return;
    this.studio.preview(link.contentId, false, link.versionNo).pipe(takeUntilDestroyed(this.destroy)).subscribe({
      next: p => { this.stimulusDoc.set(p.body['content'] ?? null); this.stimulusTitle.set(p.title); }, error: () => this.stimulusDoc.set(null)
    });
  }

  choiceRows(st: ItemStatistic) {
    const total = Object.values(st.choiceCounts).reduce((a, b) => a + b, 0) || 1;
    return Object.entries(st.choiceCounts).sort((a, b) => a[0].localeCompare(b[0])).map(([key, count]) => ({ key, count, share: Math.round(count * 100 / total) }));
  }

  /** The titles of the questions in the saved form, for the editor's list. */
  private loadFormTitles(id: string) {
    this.studio.booklet(id, false).pipe(takeUntilDestroyed(this.destroy)).subscribe({
      next: b => this.formTitles.set(Object.fromEntries(b.items.map(i => [i.contentId, i.title]))), error: () => undefined
    });
  }

  /** The titles of the content a lesson page shows (one read each; a page has at most 100 blocks). */
  private loadLessonTitles(body: Record<string, unknown>) {
    const ids = [...new Set(((body['blocks'] as { type: string; contentId?: string }[] | undefined) ?? []).filter(b => b.type === 'content' && b.contentId).map(b => b.contentId!))];
    for (const id of ids)
      this.studio.item(id).pipe(takeUntilDestroyed(this.destroy)).subscribe({ next: x => this.formTitles.update(t => ({ ...t, [id]: x.title })), error: () => undefined });
  }

  downloadQti() {
    const it = this.item(); if (!it) return;
    this.studio.qti(it.id).pipe(takeUntilDestroyed(this.destroy)).subscribe({
      next: blob => downloadBlob(blob, `${it.title.replace(/[^\p{L}\p{N} _-]/gu, '').trim() || 'soru'}-qti.zip`),
      error: e => this.error.set(problemText(e, 'Bu soru QTI olarak indirilemedi.'))
    });
  }

  setParameter(index: number, change: Partial<Parameter>) {
    this.patch({ parameters: (this.question()?.parameters ?? []).map((p, i) => i === index ? { ...p, ...change } : p) });
  }
  addParameter() {
    const list = this.question()?.parameters ?? []; const used = new Set(list.map(p => p.name));
    const name = [...'abcdefghijklmnopqrstuvwxyz'].find(c => !used.has(c)) ?? 'p' + list.length;
    this.patch({ parameters: [...list, { name, min: 1, max: 10, step: 1 }] });
  }
  removeParameter(index: number) {
    const list = (this.question()?.parameters ?? []).filter((_, i) => i !== index);
    this.patch({ parameters: list.length ? list : undefined });
  }

  kindOf(part: Part) { return slotKind(part.interaction.type); }

  /** The gaps and hottext a part can use: the stem's too when the question has one part (as the server reads them). */
  slotsFor(q: QuestionBody, index: number) {
    const sources = [q.parts.length === 1 ? q.stem : null, q.parts[index]?.prompt];
    return {
      gaps: sources.flatMap(d => slotsOf(d, 'gap')).map(x => x.id),
      hottext: sources.flatMap(d => slotsOf(d, 'hottext'))
    };
  }

  setRaw(text: string) { try { const parsed = JSON.parse(text); if (parsed && typeof parsed === 'object') this.edit(parsed); } catch { /* keep typing */ } }

  edit(body: Record<string, unknown>) {
    this.body.set(body); this.dirty.set(true); this.message.set('');
    const it = this.item(); if (it) this.studio.drafts.write(it.id, it.revision, body);
  }

  restore() { const r = this.restorable(); if (r) { this.body.set(r.body as Record<string, unknown>); this.dirty.set(true); this.loadStimulus(); } this.restorable.set(null); }
  discard() { this.studio.drafts.clear(this.id); this.restorable.set(null); }

  save() {
    const it = this.item(); const body = this.body(); if (!it || !body) return;
    this.run(this.studio.saveDraft(it.id, it.revision, body), 'Kaydedildi.', () => this.studio.drafts.clear(it.id));
  }
  saveClassification() {
    const it = this.item(); const c = this.classification(); if (!it || !c) return;
    this.run(this.studio.classify(it.id, it.revision, c), 'Sınıflandırma kaydedildi.');
  }
  saveDetails() {
    const it = this.item(); if (!it) return;
    const d = this.details;
    this.run(this.studio.saveDetails(it.id, it.revision, { title: d.title.trim(), sourceKind: d.sourceKind,
      sourceUrl: d.sourceKind === 'External' ? d.sourceUrl || null : null, license: d.sourceKind === 'External' ? d.license || null : null }), 'Bilgiler kaydedildi.');
  }
  act(action: ItemAction) {
    const it = this.item(); if (!it) return;
    if (action === 'retire' && !window.confirm('Bu içerik yayından kaldırılsın mı? Öğrencilere artık gösterilmez.')) return;
    const done: Record<ItemAction, string> = { submit: 'İncelemeye gönderildi.', 'request-changes': 'Yazara geri gönderildi.', approve: 'Onaylandı.',
      publish: 'Yayımlandı.', 'new-draft': 'Yeni taslak açıldı; düzenleyebilirsiniz.', retire: 'Yayından kaldırıldı.' };
    this.run(this.studio.act(it.id, action, it.revision, this.needsNote() ? this.note.trim() : undefined), done[action], () => this.note = '');
  }

  private run(call: ReturnType<ContentStudioService['item']>, done: string, after?: () => void) {
    this.busy.set(true); this.error.set(''); this.issues.set([]); this.message.set('');
    call.pipe(takeUntilDestroyed(this.destroy)).subscribe({
      next: item => { after?.(); this.apply(item); this.message.set(done); this.busy.set(false); },
      error: e => { this.error.set(problemText(e)); this.issues.set(problemIssues(e)); this.busy.set(false); }
    });
  }

  private load() {
    this.studio.item(this.id).pipe(takeUntilDestroyed(this.destroy)).subscribe({
      next: item => {
        this.apply(item);
        const saved = this.studio.drafts.read(item.id);
        if (saved && JSON.stringify(saved.body) !== JSON.stringify(item.working.body)) this.restorable.set(saved);
        else if (saved) this.studio.drafts.clear(item.id);
      },
      error: e => this.error.set(e?.status === 404 ? 'Bu içerik bulunamadı.' : problemText(e))
    });
  }

  private apply(item: ContentItem) {
    if (item.type === 'AssessmentForm') this.loadFormTitles(item.id);
    if (item.type === 'Lesson') this.loadLessonTitles(item.working.body);
    if (item.type === 'Question' && item.publishedVersionNo)
    {
      this.studio.statistics(item.id).pipe(takeUntilDestroyed(this.destroy)).subscribe({ next: x => this.stats.set(x), error: () => undefined });
      this.studio.discrimination(item.id).pipe(takeUntilDestroyed(this.destroy)).subscribe({ next: x => this.discrimination.set(x), error: () => this.discrimination.set(null) });
    }
    this.item.set(item); this.body.set(item.working.body); this.dirty.set(false); this.loadStimulus();
    this.classification.set(item.classification.classification); this.classificationDirty.set(false);
    this.details = { title: item.title, sourceKind: item.sourceKind, sourceUrl: item.sourceUrl, license: item.license };
  }
}
