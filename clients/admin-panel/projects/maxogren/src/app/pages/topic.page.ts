import { Component, effect, inject, input, signal } from '@angular/core';
import { Router, RouterLink } from '@angular/router';
import { forkJoin } from 'rxjs';
import { Favorite, LearningApi, TeacherItem, TestHistoryRow, TopicItem, TopicPage, TopicProgress, minutesText, percentText } from '../learning-api';
import { problem } from '../session';
import { TutorApi } from '../tutor-api';

const TESTS = new Set(['TopicTest', 'Practice', 'PastQuestions']);

/** Konu sayfası: the topic's package grouped by role, the student's progress on it and the tests they took. */
@Component({
  selector: 'mo-topic', standalone: true, imports: [RouterLink],
  template: `@if (page(); as p) {
      <nav class="crumbs" aria-label="Konum"><a routerLink="/derslerim">Derslerim</a><span aria-hidden="true">›</span>
        <a [routerLink]="['/ders', p.lessonId]">{{ p.lessonName }}</a><span aria-hidden="true">›</span><span>{{ p.unitName }}</span></nav>
      <div class="row head"><h1>{{ p.name }}</h1><span class="spacer"></span>
        <button type="button" class="primary" (click)="adaptive()" [disabled]="busy()">Bana göre soru çöz</button>
        @if (tutor.enabled()) { <a class="button" [routerLink]="['/yardimci', p.topicId]">Çalışma yardımcısına sor</a> }
        <button type="button" (click)="toggleFavorite()" [attr.aria-pressed]="!!favorite()">{{ favorite() ? 'Takipten çıkar' : 'Takibe al' }}</button></div>
      @if (progress(); as pr) {
        <p class="lead">
          @switch (pr.status) { @case ('Completed') { Bu konuyu tamamladın{{ pr.bestScorePercent !== null ? ' · en iyi test ' + percent(pr.bestScorePercent) : '' }}. }
            @case ('InProgress') { {{ pr.itemsCompleted }} / {{ pr.itemsTotal }} içerik bitti. } @default { Konuya anlatımla başlayabilirsin. } }
        </p>
      }
      @if (error()) { <p class="alert" role="alert">{{ error() }}</p> }
      <div class="stack">
        @for (s of p.sections; track s.role) {
          <section class="card reveal" [attr.aria-labelledby]="'s' + s.role">
            <h2 [id]="'s' + s.role">{{ s.name }}</h2>
            <ul class="items">
              @for (item of s.items; track item.id) {
                <li>
                  @if (isTest(item)) {
                    <button type="button" class="item" (click)="startTest(item)" [disabled]="busy()">
                      <span class="name">{{ item.title }}</span><span class="chip">Teste başla</span></button>
                  } @else {
                    <a class="item" [routerLink]="['/icerik', item.id]">
                      <span class="name">{{ item.title }}</span>
                      <span class="muted">{{ typeName(item.contentType) }}{{ item.estimatedMinutes ? ' · ' + minutes(item.estimatedMinutes) : '' }}</span>
                      @if (done(item.id)) { <span class="chip done">Bitti</span> }
                    </a>
                  }
                </li>
              }
            </ul>
          </section>
        }
        @if (teacherItems().length) {
          <section class="card reveal" aria-labelledby="from-teacher">
            <h2 id="from-teacher">Öğretmeninden</h2>
            <ul class="items">@for (t of teacherItems(); track t.contentId) {
              <li><a class="item" [routerLink]="['/icerik', t.contentId]" [queryParams]="{ ogretmen: p.topicId }">
                <span class="name">{{ t.title }}</span><span class="muted">{{ typeName(t.type) }}, {{ t.className }}</span></a></li> }</ul>
          </section>
        }
        @if (history().length) {
          <section class="card" aria-labelledby="hist">
            <h2 id="hist">Bu konudaki testlerin</h2>
            <ul class="items">@for (h of history(); track h.id) {
              <li><a class="item" [routerLink]="['/test', h.id, 'sonuc']"><span class="name">{{ date(h.submittedAt) }}</span>
                <span class="muted">{{ h.correct }} doğru · {{ h.wrong }} yanlış · {{ h.empty }} boş</span><span class="chip">{{ percent(h.percent) }}</span></a></li> }</ul>
          </section>
        }
      </div>
    } @else if (error()) { <p class="alert" role="alert">{{ error() }}</p> } @else { <p class="muted" role="status">Konu yükleniyor…</p> }`,
  styles: [`.head h1{margin:0}.items{list-style:none;margin:0;padding:0;display:grid;gap:6px}
    .item{display:flex;flex-wrap:wrap;gap:8px 12px;align-items:center;width:100%;text-align:left;padding:12px 14px;border-radius:var(--ds-radius-control);
      color:var(--ds-text);text-decoration:none;min-height:44px;background:transparent;border:1px solid transparent}
    .item:hover{background:var(--ds-nav)}.item .name{flex:1;min-width:12rem;font-weight:500}`]
})
export class TopicPageComponent {
  private readonly api = inject(LearningApi);
  private readonly router = inject(Router);
  readonly tutor = inject(TutorApi);
  readonly id = input.required<string>();
  readonly page = signal<TopicPage | null>(null);
  readonly progress = signal<TopicProgress | null>(null);
  readonly history = signal<TestHistoryRow[]>([]);
  readonly favorite = signal<Favorite | null>(null);
  readonly teacherItems = signal<TeacherItem[]>([]);
  readonly busy = signal(false);
  readonly error = signal('');
  readonly percent = percentText;
  readonly minutes = minutesText;

  constructor() {
    effect(() => {
      const id = this.id();
      this.page.set(null); this.error.set('');
      forkJoin({ page: this.api.topic(id), progress: this.api.topicProgress(id), history: this.api.history(id), favorites: this.api.favorites() }).subscribe({
        next: r => {
          this.page.set(r.page); this.progress.set(r.progress); this.history.set(r.history);
          this.favorite.set(r.favorites.find(f => f.kind === 'Topic' && f.targetId === id) ?? null);
        },
        error: e => this.error.set(problem(e, 'Konu yüklenemedi.'))
      });
      this.teacherItems.set([]);
      this.api.teacherItems(id).subscribe({ next: list => this.teacherItems.set(list), error: () => undefined });
    });
  }

  isTest(item: TopicItem): boolean { return TESTS.has(item.role); }
  done(itemId: string): boolean { return !!this.progress()?.items.find(row => row.itemId === itemId)?.completedAt; }
  typeName(type: string): string {
    return ({ Video: 'Video', Audio: 'Sesli anlatım', Document: 'Belge', Lesson: 'Ders sayfası', Html5Activity: 'Etkinlik', H5P: 'Etkinlik', Game: 'Oyun' } as Record<string, string>)[type] ?? type;
  }
  date(value: string): string { return new Date(value).toLocaleString('tr-TR', { dateStyle: 'medium', timeStyle: 'short' }); }

  startTest(item: TopicItem): void {
    this.busy.set(true); this.error.set('');
    this.api.startTest(item.id).subscribe({
      next: session => { this.busy.set(false); void this.router.navigate(['/test', session.id]); },
      error: e => { this.busy.set(false); this.error.set(problem(e, 'Test başlatılamadı.')); }
    });
  }

  /** ADR-004 L5.2: up to ten questions of the topic at the student's level. */
  adaptive(): void {
    this.busy.set(true); this.error.set('');
    this.api.adaptiveTest(this.id()).subscribe({
      next: session => { this.busy.set(false); void this.router.navigate(['/test', session.id]); },
      error: e => { this.busy.set(false); this.error.set(problem(e, 'Sorular hazırlanamadı.')); }
    });
  }

  toggleFavorite(): void {
    const current = this.favorite();
    if (current) this.api.removeFavorite(current.id).subscribe({ next: () => this.favorite.set(null), error: e => this.error.set(problem(e)) });
    else this.api.addFavorite('Topic', this.id()).subscribe({ next: f => this.favorite.set(f), error: e => this.error.set(problem(e)) });
  }
}
