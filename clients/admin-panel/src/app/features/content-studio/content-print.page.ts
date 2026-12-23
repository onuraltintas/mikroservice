import { Component, DestroyRef, OnInit, ViewEncapsulation, computed, inject, signal, ChangeDetectionStrategy } from '@angular/core';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { firstValueFrom } from 'rxjs';
import { Booklet, ContentStudioService } from './content-studio.service';
import { RichViewComponent } from './rich-text';
import { QuestionPreviewComponent } from './question-preview';
import { problemText } from './studio-ui';

type Section = { id: string; title: string; timeLimitMinutes?: number; items: { contentId: string; versionNo: number; points?: number }[] };

/**
 * ADR-002 F2: "PDF çıktısı" — the booklet of a test as print-ready A4 pages (cover, sections, questions in two columns, an
 * optional answer key). The browser's print dialog saves it as PDF, with formulas as KaTeX draws them on screen.
 */
@Component({
  selector: 'app-content-print', standalone: true, encapsulation: ViewEncapsulation.None, imports: [RouterLink, RichViewComponent, QuestionPreviewComponent],
  template: `<div class="print-page">
    <div class="no-print bar"><a [routerLink]="['/dashboard/icerik', id]">← Düzenleyiciye dön</a><span class="spacer"></span>
      <label><input type="checkbox" [checked]="withAnswers()" (change)="toggle($any($event.target).checked)"> Cevap anahtarı ekle</label>
      <button type="button" (click)="print()" [disabled]="!booklet()">Yazdır / PDF olarak kaydet</button></div>
    @if (error()) { <p role="alert" class="no-print">{{ error() }}</p> }
    @if (booklet(); as b) {
      @if (b.missing.length) { <p role="alert" class="no-print">{{ b.missing.length }} soru yayımlanmış sürüm olmadığı için kitapçığa alınmadı.</p> }
      <article class="booklet">
        <header class="cover"><h1>{{ b.title }}</h1>
          <p>{{ count() }} soru{{ minutes() ? ' · ' + minutes() + ' dakika' : '' }}{{ penalty() }}</p>
          @if (b.form['instructions']) { <app-rich-view [doc]="b.form['instructions']" [resolve]="resolver" /> }
          <p class="name">Ad Soyad: ______________________ &nbsp; Sınıf / No: __________</p></header>
        @for (s of sections(); track s.id) {
          <section class="sec"><h2>{{ s.title }}{{ s.timeLimitMinutes ? ' (' + s.timeLimitMinutes + ' dk)' : '' }}</h2>
            <div class="cols">
              @for (q of s.items; track q.contentId) {
                @if (item(q.contentId); as it) {
                  @if (it.stimulusId && firstOfStimulus(q.contentId)) { <div class="stimulus"><app-rich-view [doc]="$safeNavigationMigration(b.stimuli[it.stimulusId]?.content)" [resolve]="resolver" /></div> }
                  <div class="q"><span class="qn">{{ numberOf(q.contentId) }}.</span><app-question-preview [value]="it.body" [answers]="false" [resolve]="resolver" /></div>
                }
              }
            </div>
          </section>
        }
        @if (withAnswers()) {
          <section class="key"><h2>Cevap anahtarı</h2>
            <table><tbody>@for (k of key(); track k.n) { <tr><td>{{ k.n }}</td><td>{{ k.answer }}</td></tr> }</tbody></table></section>
        }
      </article>
    } @else if (!error()) { <p role="status">Kitapçık hazırlanıyor…</p> }
  </div>`,
  changeDetection: ChangeDetectionStrategy.Eager,
  styles: [`.print-page .bar{display:flex;gap:1rem;align-items:center;margin-bottom:1rem}.print-page .spacer{flex:1}
    .print-page button{font:inherit;border:1px solid var(--ui-brand);border-radius:.4rem;padding:.45rem .8rem;min-height:44px;background:var(--ui-brand);color:var(--ui-on-brand,#fff);cursor:pointer}
    .booklet{background:#fff;color:#000;max-width:210mm;margin:0 auto;padding:12mm;font-size:10.5pt;line-height:1.4}
    .booklet h1{font-size:18pt;margin:0 0 .25rem}.booklet h2{font-size:12pt;border-bottom:1.5px solid #000;padding-bottom:2pt;margin:12pt 0 6pt;column-span:all}
    .booklet .cover{border:1.5px solid #000;padding:8pt;margin-bottom:10pt}.booklet .name{margin-top:10pt}
    .booklet .cols{column-count:2;column-gap:8mm;column-rule:1px solid #999}
    .booklet .q{break-inside:avoid;display:grid;grid-template-columns:auto 1fr;gap:4pt;margin-bottom:10pt}.booklet .qn{font-weight:700}
    .booklet .stimulus{break-inside:avoid;border:1px solid #000;padding:6pt;margin-bottom:8pt}
    .booklet .key{break-before:page}.booklet .key table{border-collapse:collapse;columns:4}.booklet .key td{border:1px solid #000;padding:2pt 6pt}
    @media print{body *{visibility:hidden}.print-page,.print-page *{visibility:visible}.print-page{position:absolute;left:0;top:0;width:100%}
      .no-print{display:none!important}.booklet{padding:0;max-width:none}@page{size:A4;margin:12mm}}`]
})
export class ContentPrintPage implements OnInit {
  private readonly studio = inject(ContentStudioService);
  private readonly route = inject(ActivatedRoute);
  private readonly destroy = inject(DestroyRef);
  readonly booklet = signal<Booklet | null>(null);
  readonly withAnswers = signal(false);
  readonly error = signal('');
  readonly id = this.route.snapshot.paramMap.get('id') ?? '';
  readonly sections = computed(() => ((this.booklet()?.form['sections'] as Section[] | undefined) ?? []));
  readonly order = computed(() => this.sections().flatMap(s => s.items.map(i => i.contentId)).filter(id => this.item(id)));
  readonly count = computed(() => this.order().length);
  readonly minutes = computed(() => this.booklet()?.form['timeLimitMinutes'] as number | undefined);
  readonly penalty = computed(() => {
    const p = ((this.booklet()?.form['settings'] ?? {}) as { wrongPenalty?: number }).wrongPenalty ?? 0;
    return p > 0 ? ` · ${Math.round(1 / p)} yanlış 1 doğruyu götürür` : '';
  });
  readonly key = computed(() => this.order().map((id, i) => ({ n: i + 1, answer: answerText(this.item(id)?.body) })));
  readonly resolver = (assetId: string) => firstValueFrom(this.studio.assetUrl(assetId));

  ngOnInit() {
    this.withAnswers.set(this.route.snapshot.queryParamMap.get('anahtar') === '1');
    this.load();
  }

  item(id: string) { return this.booklet()?.items.find(i => i.contentId === id) ?? null; }
  numberOf(id: string) { return this.order().indexOf(id) + 1; }
  /** A shared text is printed once, above the first of its questions. */
  firstOfStimulus(id: string) {
    const stimulus = this.item(id)?.stimulusId;
    return this.order().find(x => this.item(x)?.stimulusId === stimulus) === id;
  }
  toggle(on: boolean) { this.withAnswers.set(on); this.load(); }
  print() { window.print(); }

  private load() {
    this.studio.booklet(this.id, this.withAnswers()).pipe(takeUntilDestroyed(this.destroy)).subscribe({
      next: b => this.booklet.set(b), error: e => this.error.set(e?.status === 404 ? 'Bu test bulunamadı.' : problemText(e))
    });
  }
}

/** The answer of a question for the key: choice letters, true/false, numbers, accepted words; "—" for teacher-scored ones. */
export function answerText(body: Record<string, unknown> | undefined): string {
  const parts = (body?.['parts'] as { interaction: Record<string, unknown> }[] | undefined) ?? [];
  return parts.map(p => {
    const i = p.interaction; const c = i['correct'];
    if (typeof c === 'string') return c;
    if (typeof c === 'boolean') return c ? 'D' : 'Y';
    if (Array.isArray(c)) return c.join(', ');
    if (Array.isArray(i['accepted'])) return (i['accepted'] as string[]).join(' / ');
    if (typeof i['answer'] === 'number' || typeof i['answer'] === 'string') return String(i['answer']);
    return '—';
  }).join(' · ') || '—';
}
