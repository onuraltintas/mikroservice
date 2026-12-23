import { Component, effect, inject, input, signal, ChangeDetectionStrategy } from '@angular/core';
import { RouterLink } from '@angular/router';
import { QuestionPreviewComponent } from '../../../../../src/app/features/content-studio/question-preview';
import { AnswerOutcome, LearningApi, ResultQuestion, TestResult, percentText } from '../learning-api';
import { QuestionPlayerComponent } from '../question-player';
import { problem } from '../session';

/** Test sonucu: the score, and each question with the student's answer, the key and the solution. */
@Component({
  selector: 'mo-result', standalone: true, imports: [RouterLink, QuestionPlayerComponent, QuestionPreviewComponent],
  template: `@if (result(); as r) {
      <nav class="crumbs" aria-label="Konum"><a [routerLink]="['/konu', r.topicId]">Konuya dön</a></nav>
      <h1>Test sonucun</h1>
      <div class="grid summary">
        <div class="card reveal"><span class="muted">Başarı</span><strong>{{ percent(r.percent) }}</strong></div>
        <div class="card reveal"><span class="muted">Doğru</span><strong>{{ r.correct }}</strong></div>
        <div class="card reveal"><span class="muted">Yanlış</span><strong>{{ r.wrong }}</strong></div>
        <div class="card reveal"><span class="muted">Boş</span><strong>{{ r.empty }}</strong></div>
        <div class="card reveal"><span class="muted">Net</span><strong>{{ net(r.net) }}</strong></div>
      </div>
      @if (r.needsManual) { <p class="muted">Açık uçlu cevapların öğretmen değerlendirince puana eklenir.</p> }
      <div class="stack">
        @for (q of r.questions; track q.index) {
          <section class="card" [attr.aria-label]="q.index + '. soru'">
            <div class="row"><h2>{{ q.index }}. soru</h2><span class="spacer"></span>
              <span class="chip" [class.done]="q.outcome === 'Correct'" [class.warn]="q.outcome === 'Wrong' || q.outcome === 'Partial'">{{ outcome(q.outcome) }}</span></div>
            @if (q.solution) {
              <h3>Senin cevabın</h3>
              <mo-question [value]="q.solution" [responses]="q.response?.parts ?? {}" [readonly]="true" [key]="'r' + q.index" [resolve]="resolverFor(q)" />
              <details><summary>Doğru cevap ve çözüm</summary><app-question-preview [value]="q.solution" [answers]="true" [resolve]="resolverFor(q)" /></details>
            } @else { <p class="muted">Bu soru artık yayında değil.</p> }
          </section>
        }
      </div>
    } @else if (error()) { <p class="alert" role="alert">{{ error() }}</p> } @else { <p class="muted" role="status">Sonuç yükleniyor…</p> }`,
  changeDetection: ChangeDetectionStrategy.Eager,
  styles: [`.summary{grid-template-columns:repeat(auto-fill,minmax(140px,1fr));margin:16px 0}.summary .card{display:grid;gap:4px}
    .summary strong{font-size:28px;color:var(--ds-primary)}details{margin-top:12px}summary{cursor:pointer;min-height:44px;display:flex;align-items:center;font-weight:600}`]
})
export class ResultPage {
  private readonly api = inject(LearningApi);
  readonly id = input.required<string>();
  readonly result = signal<TestResult | null>(null);
  readonly error = signal('');
  readonly percent = percentText;

  constructor() {
    effect(() => this.api.result(this.id()).subscribe({ next: r => { this.resolvers.clear(); this.result.set(r); }, error: e => this.error.set(problem(e, 'Sonuç yüklenemedi.')) }));
  }

  /** 11.12.2026 live test: the result showed the images' alternative text only; they come with the result now. */
  resolverFor(question: ResultQuestion) {
    let resolver = this.resolvers.get(question.index);
    if (!resolver) {
      const links = new Map((question.media ?? []).map(link => [link.assetId, link.url]));
      resolver = (assetId: string) => links.has(assetId) ? Promise.resolve(links.get(assetId)!) : Promise.reject(new Error('missing'));
      this.resolvers.set(question.index, resolver);
    }
    return resolver;
  }
  private readonly resolvers = new Map<number, (assetId: string) => Promise<string>>();

  net(value: number): string { return value.toLocaleString('tr-TR', { maximumFractionDigits: 2 }); }
  outcome(value: AnswerOutcome): string {
    return ({ Correct: 'Doğru', Wrong: 'Yanlış', Empty: 'Boş', Partial: 'Kısmen doğru', Manual: 'Öğretmen değerlendirecek' } as Record<AnswerOutcome, string>)[value];
  }
}
