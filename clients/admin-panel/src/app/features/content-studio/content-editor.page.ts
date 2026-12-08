import { Component, DestroyRef, ElementRef, OnInit, computed, inject, signal, viewChild } from '@angular/core';
import { DatePipe } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { firstValueFrom } from 'rxjs';
import { BodyIssue, Classification, ContentItem, ContentMe, ContentStatus, ContentStudioService, ItemAction, JsonDoc, STATUS_LABELS, emptyClassification } from './content-studio.service';
import { RichTextComponent, slotsOf } from './rich-text';
import { INTERACTIONS, Interaction, InteractionEditorComponent, newInteraction, slotKind } from './interaction-editor';
import { ClassificationPickerComponent } from './classification-picker';
import { QuestionPreviewComponent } from './question-preview';
import { STUDIO_STYLES, problemIssues, problemText } from './studio-ui';

type Part = { id: string; points: number; prompt?: JsonDoc; interaction: Interaction };
type QuestionBody = { stem: JsonDoc; parts: Part[]; solution?: JsonDoc; hint?: JsonDoc } & Record<string, unknown>;
type Tab = 'question' | 'classification' | 'details' | 'history';

/**
 * ADR-002 F1: the question editor. Decisions of 07.12.2026: changes are saved only with "Kaydet" and are kept in the
 * browser until then (a reload offers them back); the preview pane can be closed; the review actions follow the user's roles.
 */
@Component({
  selector: 'app-content-editor', standalone: true,
  imports: [FormsModule, RouterLink, DatePipe, RichTextComponent, InteractionEditorComponent, ClassificationPickerComponent, QuestionPreviewComponent],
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
                    <app-interaction-editor [value]="p.interaction" [resolve]="resolver" [slots]="slotsFor(q, n)" [imagePicker]="picker" (changed)="setPart(n, { interaction: $event })" />
                  </div>
                }
                <div class="row"><button type="button" (click)="addPart()" [disabled]="q.parts.length >= 10">Bölüm ekle (çok bölümlü soru)</button></div>
                <div class="card"><h3>Çözüm</h3>
                  <app-rich-text label="Çözüm" [value]="q.solution" [resolve]="resolver" [imagePicker]="picker" (changed)="patch({ solution: $event })" /></div>
                <div class="card"><h3>İpucu <small>(isteğe bağlı)</small></h3>
                  <app-rich-text label="İpucu" [compact]="true" [value]="q.hint" [resolve]="resolver" (changed)="patch({ hint: $event })" /></div>
              } @else {
                <div class="card"><h3>İçerik (JSON)</h3><p class="muted">Bu içerik türünün düzenleyicisi sonraki adımda geliyor.</p>
                  <textarea rows="16" spellcheck="false" [ngModel]="rawJson()" (ngModelChange)="setRaw($event)"></textarea></div>
              }
            </div>
            @if (showPreview()) {
              <aside class="card preview" aria-label="Önizleme">
                <div class="row"><h3>Öğrenci önizlemesi</h3><span class="spacer"></span>
                  <label class="check"><input type="checkbox" [checked]="previewAnswers()" (change)="previewAnswers.set($any($event.target).checked)">Yanıtları göster</label></div>
                <app-question-preview [value]="body()" [answers]="previewAnswers()" [resolve]="resolver" />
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
          <div><strong>İncelemeye göndermeden önce tamamlanacaklar ({{ it.reviewIssues.length }})</strong>
            <ul class="issues">@for (i of it.reviewIssues; track $index) { <li><code>{{ i.path }}</code> {{ i.message }}</li> }</ul></div>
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
  styles: [STUDIO_STYLES + `
    .tabs{display:flex;gap:.25rem;border-bottom:1px solid var(--ui-brand-soft);overflow-x:auto}
    .tabs button{border:0;border-bottom:3px solid transparent;border-radius:0}.tabs button.on{border-bottom-color:var(--ui-brand);font-weight:600}
    .split{display:grid;grid-template-columns:minmax(0,1fr) minmax(0,1fr);gap:1rem;align-items:start}.split.single{grid-template-columns:minmax(0,1fr)}
    .preview{position:sticky;top:1rem;max-height:calc(100vh - 2rem);overflow:auto}
    @media (max-width: 1100px){.split{grid-template-columns:minmax(0,1fr)}.preview{position:static;max-height:none}}
    .notice{display:flex;flex-wrap:wrap;gap:.5rem;align-items:center}.review{position:sticky;bottom:0;z-index:1;background:var(--ui-surface,#fff)}
    [inert]{opacity:.7}`]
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
  readonly tabs: [Tab, string][] = [['question', 'Soru'], ['classification', 'Sınıflandırma'], ['details', 'Bilgiler'], ['history', 'Sürümler']];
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
    const alt = window.prompt('Görselin alternatif metni (görme engelli öğrenciler için ne gösterdiğini yazın):')?.trim();
    if (!alt) { this.error.set('Görsel eklenmedi: alternatif metin zorunludur.'); return null; }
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

  private edit(body: Record<string, unknown>) {
    this.body.set(body); this.dirty.set(true); this.message.set('');
    const it = this.item(); if (it) this.studio.drafts.write(it.id, it.revision, body);
  }

  restore() { const r = this.restorable(); if (r) { this.body.set(r.body as Record<string, unknown>); this.dirty.set(true); } this.restorable.set(null); }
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
    this.item.set(item); this.body.set(item.working.body); this.dirty.set(false);
    this.classification.set(item.classification.classification); this.classificationDirty.set(false);
    this.details = { title: item.title, sourceKind: item.sourceKind, sourceUrl: item.sourceUrl, license: item.license };
  }
}
