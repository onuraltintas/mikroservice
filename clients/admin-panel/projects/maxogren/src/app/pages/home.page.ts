import { Component, inject, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { forkJoin } from 'rxjs';
import { Catalog, LearningApi, Report, lessonLabel, minutesText, percentText } from '../learning-api';
import { LearningSession, problem } from '../session';

/** Ana sayfa (Derslerim): the lessons the student's packages open, and a short summary of their week. */
@Component({
  selector: 'mo-home', standalone: true, imports: [RouterLink],
  template: `<h1>Merhaba{{ session.name() ? ', ' + session.name() : '' }}</h1>
    <p class="lead">Bugün hangi konuya çalışacaksın?</p>
    @if (error()) { <p class="alert" role="alert">{{ error() }} <button type="button" (click)="load()">Yeniden dene</button></p> }
    @if (report(); as r) {
      <div class="grid summary" aria-label="Özet">
        <div class="card reveal"><span class="muted">Tamamlanan konu</span><strong>{{ r.topicsCompleted }}</strong></div>
        <div class="card reveal"><span class="muted">Çalışma süresi</span><strong>{{ minutes(r.studyMinutes) }}</strong></div>
        <div class="card reveal"><span class="muted">Çözülen test</span><strong>{{ r.tests }}</strong></div>
        <div class="card reveal"><span class="muted">Test ortalaması</span><strong>{{ percent(r.averagePercent) }}</strong></div>
      </div>
    }
    <h2 class="section-title">Derslerim</h2>
    @if (catalog(); as c) {
      @if (!c.hasAccess) {
        <div class="card empty">Henüz bir paketin yok. Paket aldığında ya da öğretmenin sana açtığında dersler burada görünür.
          <p><a class="button primary" routerLink="/paketlerim">Paketleri gör</a></p></div>
      } @else {
        <div class="grid">
          @for (l of c.lessons; track l.id; let i = $index) {
            <a class="card lesson reveal" [routerLink]="['/ders', l.id]" [style.animation-delay.ms]="Math.min(i * 40, 300)">
              <span class="chip">{{ label(l) || 'Ders' }}</span>
              <h3>{{ l.name }}</h3>
              <p class="muted">{{ l.topicCount }} konu</p>
            </a>
          } @empty { <div class="card empty">Paketindeki derslerin içerikleri hazırlanıyor. Yakında burada olacak.</div> }
        </div>
      }
    } @else if (!error()) { <p class="muted" role="status">Dersler yükleniyor…</p> }`,
  styles: [`.summary{grid-template-columns:repeat(auto-fill,minmax(180px,1fr));margin-bottom:28px}
    .summary .card{display:grid;gap:4px}.summary strong{font-size:28px;color:var(--ds-primary)}
    .section-title{margin-top:8px}.lesson h3{margin-top:10px}`]
})
export class HomePage {
  readonly session = inject(LearningSession);
  private readonly api = inject(LearningApi);
  readonly catalog = signal<Catalog | null>(null);
  readonly report = signal<Report | null>(null);
  readonly error = signal('');
  readonly Math = Math;
  readonly label = lessonLabel;
  readonly percent = percentText;
  readonly minutes = minutesText;

  constructor() { this.load(); }

  load(): void {
    this.error.set('');
    forkJoin({ catalog: this.api.catalog(), report: this.api.report() }).subscribe({
      next: ({ catalog, report }) => { this.catalog.set(catalog); this.report.set(report); },
      error: e => this.error.set(problem(e, 'Derslerin yüklenemedi.'))
    });
  }
}
