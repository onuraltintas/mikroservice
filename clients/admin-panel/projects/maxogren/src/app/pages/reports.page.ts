import { Component, inject, signal, ChangeDetectionStrategy } from '@angular/core';
import { RouterLink } from '@angular/router';
import { LearningApi, MasteryLevel, OutcomeMastery, Report, minutesText, percentText } from '../learning-api';
import { problem } from '../session';

/** Raporlarım: totals, each lesson's progress and the latest tests. Values are in the bars' labels, not only in colour. */
@Component({
  selector: 'mo-reports', standalone: true, imports: [RouterLink],
  template: `<h1>Raporlarım</h1>
    <p class="lead">Ne kadar çalıştığını ve testlerde nasıl gittiğini burada görürsün.</p>
    @if (report(); as r) {
      <div class="grid summary">
        <div class="card reveal"><span class="muted">Tamamlanan konu</span><strong>{{ r.topicsCompleted }}</strong><span class="muted">{{ r.topicsStarted }} konuya başladın</span></div>
        <div class="card reveal"><span class="muted">Çalışma süresi</span><strong>{{ minutes(r.studyMinutes) }}</strong></div>
        <div class="card reveal"><span class="muted">Test ortalaması</span><strong>{{ percent(r.averagePercent) }}</strong><span class="muted">{{ r.tests }} test</span></div>
        <div class="card reveal"><span class="muted">Cevaplar</span><strong>{{ r.correct }} D · {{ r.wrong }} Y</strong><span class="muted">{{ r.empty }} boş</span></div>
      </div>
      @if (r.correct + r.wrong + r.empty > 0) {
        <div class="card split" role="img" [attr.aria-label]="r.correct + ' doğru, ' + r.wrong + ' yanlış, ' + r.empty + ' boş'">
          <span class="seg ok-seg" [style.flex]="r.correct"></span><span class="seg bad-seg" [style.flex]="r.wrong"></span><span class="seg empty-seg" [style.flex]="r.empty"></span>
        </div>
      }
      <section class="card" aria-labelledby="by-lesson">
        <h2 id="by-lesson">Derslere göre</h2>
        @if (r.lessons.length) {
          <table><thead><tr><th scope="col">Ders</th><th scope="col">Tamamlanan konu</th><th scope="col">Test</th><th scope="col">Ortalama</th><th scope="col">Süre</th></tr></thead><tbody>
            @for (l of r.lessons; track l.lessonId) { <tr><th scope="row"><a [routerLink]="['/ders', l.lessonId]">{{ l.lessonName || 'Ders' }}</a></th>
              <td>{{ l.topicsCompleted }} / {{ l.topicsStarted }}</td><td>{{ l.tests }}</td>
              <td><div class="cell"><div class="bar-track"><div class="bar-fill" [style.width.%]="l.averagePercent ?? 0"></div></div>{{ percent(l.averagePercent) }}</div></td>
              <td>{{ minutes(l.studyMinutes) }}</td></tr> }
          </tbody></table>
        } @else { <p class="empty">Bir konuya çalışınca raporun burada oluşur.</p> }
      </section>
      <section class="card" aria-labelledby="gaps" data-testid="gaps">
        <h2 id="gaps">Eksiklerim</h2>
        @if (gaps().length) {
          <p class="muted">Bu kazanımlarda cevaplarının yarısından fazlası doğru değil. Konuya dönüp anlatımı ve alıştırmaları tekrar etmek iyi gelir.</p>
          <ul class="plain">@for (g of gaps(); track g.outcomeId) {
            <li class="gap"><span><strong>{{ g.code }}</strong> {{ g.name }}<br><small class="muted">{{ g.lessonName }}{{ g.topicName ? ', ' + g.topicName : '' }}, {{ g.answered }} cevap, {{ percent(g.percent) }}</small></span>
              @if (g.topicId) { <a class="button" [routerLink]="['/konu', g.topicId]">Konuya dön</a> }</li> }</ul>
        } @else if (mastery().length) { <p>Şu an eksik görünen bir kazanımın yok. Böyle devam!</p> }
        @else { <p class="muted">Test çözdükçe hangi kazanımlarda zorlandığın burada görünür.</p> }
      </section>
      @if (mastery().length) {
        <section class="card" aria-labelledby="outcomes">
          <h2 id="outcomes">Kazanımlarım</h2>
          <table><thead><tr><th scope="col">Kazanım</th><th scope="col">Cevap</th><th scope="col">Başarı</th><th scope="col">Durum</th></tr></thead><tbody>
            @for (m of mastery(); track m.outcomeId) {
              <tr><td><strong>{{ m.code }}</strong> {{ m.name }}</td><td>{{ m.answered }}</td><td>{{ percent(m.percent) }}</td>
                <td><span class="chip" [class.done]="m.level === 'Mastered'" [class.warn]="m.level === 'Gap'">{{ levelName(m.level) }}</span></td></tr>
            }</tbody></table>
        </section>
      }
      @if (r.recentTests.length) {
        <section class="card" aria-labelledby="recent">
          <h2 id="recent">Son testlerin</h2>
          <ul class="plain">@for (t of r.recentTests; track t.id) {
            <li><a [routerLink]="['/test', t.id, 'sonuc']">{{ date(t.submittedAt) }}</a> · {{ t.correct }} doğru, {{ t.wrong }} yanlış, {{ t.empty }} boş · {{ percent(t.percent) }}</li> }</ul>
        </section>
      }
      <section class="card" aria-labelledby="my-data">
        <h2 id="my-data">Verilerin</h2>
        <p class="muted">maxöğren'in senin hakkında tuttuğu her şeyi (çalışmalar, testler, notlar) bir dosya olarak indirebilirsin.</p>
        <button type="button" (click)="download()" [disabled]="downloading()">{{ downloading() ? 'Hazırlanıyor…' : 'Verilerimi indir' }}</button>
      </section>
    } @else if (error()) { <p class="alert" role="alert">{{ error() }}</p> } @else { <p class="muted" role="status">Rapor yükleniyor…</p> }`,
  changeDetection: ChangeDetectionStrategy.Eager,
  styles: [`.summary{grid-template-columns:repeat(auto-fill,minmax(200px,1fr));margin-bottom:16px}.summary .card{display:grid;gap:4px}
    .summary strong{font-size:26px;color:var(--ds-primary)}.stack,section{margin-top:16px}
    .split{display:flex;height:16px;padding:0;overflow:hidden;gap:2px}.seg{display:block;min-width:0}
    .ok-seg{background:var(--ds-success)}.bad-seg{background:var(--ds-accent)}.empty-seg{background:var(--ds-field)}
    table{width:100%;border-collapse:collapse}td,th{padding:10px 8px;border-bottom:1px solid var(--ds-line);text-align:left}
    .cell{display:grid;grid-template-columns:1fr auto;gap:8px;align-items:center;min-width:140px}.plain{list-style:none;padding:0;display:grid;gap:8px}
    .gap{display:flex;flex-wrap:wrap;gap:8px 16px;align-items:center;justify-content:space-between}`]
})
export class ReportsPage {
  private readonly api = inject(LearningApi);
  readonly report = signal<Report | null>(null);
  readonly mastery = signal<OutcomeMastery[]>([]);
  readonly gaps = signal<OutcomeMastery[]>([]);
  readonly error = signal('');
  readonly percent = percentText;
  readonly minutes = minutesText;

  constructor() {
    this.api.report().subscribe({ next: r => this.report.set(r), error: e => this.error.set(problem(e, 'Rapor yüklenemedi.')) });
    // ADR-004 L5.1: a failure here leaves the rest of the report as it is.
    this.api.mastery().subscribe({ next: list => { this.mastery.set(list); this.gaps.set(list.filter(m => m.level === 'Gap').sort((a, b) => a.percent - b.percent)); }, error: () => undefined });
  }

  levelName(level: MasteryLevel): string {
    return ({ Mastered: 'Ustalaştın', Developing: 'Gelişiyor', Gap: 'Eksik', TooFew: 'Az cevap' } as Record<MasteryLevel, string>)[level];
  }

  readonly downloading = signal(false);

  date(value: string): string { return new Date(value).toLocaleString('tr-TR', { dateStyle: 'medium', timeStyle: 'short' }); }

  download(): void {
    this.downloading.set(true);
    this.api.exportData().subscribe({
      next: blob => {
        this.downloading.set(false);
        const url = URL.createObjectURL(blob);
        const link = document.createElement('a');
        link.href = url; link.download = 'maxogren-verilerim.json'; link.click();
        setTimeout(() => URL.revokeObjectURL(url), 1000);
      },
      error: e => { this.downloading.set(false); this.error.set(problem(e, 'Verilerin indirilemedi.')); }
    });
  }
}
