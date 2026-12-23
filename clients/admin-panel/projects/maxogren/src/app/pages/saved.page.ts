import { Component, inject, signal, ChangeDetectionStrategy } from '@angular/core';
import { RouterLink } from '@angular/router';
import { forkJoin } from 'rxjs';
import { Favorite, FlaggedQuestion, LearningApi, Note } from '../learning-api';
import { problem } from '../session';

/** Takibimdekiler: followed topics and items, the questions marked to look at again, and every note. */
@Component({
  selector: 'mo-saved', standalone: true, imports: [RouterLink],
  template: `<h1>Takibimdekiler</h1>
    <p class="lead">Takibe aldığın konular, sonra bakmak için işaretlediğin sorular ve notların.</p>
    @if (error()) { <p class="alert" role="alert">{{ error() }}</p> }
    <div class="stack">
      <section class="card" aria-labelledby="fav">
        <h2 id="fav">Takip ettiklerin</h2>
        <ul class="plain">@for (f of favorites(); track f.id) {
          <li><a [routerLink]="f.kind === 'Topic' ? ['/konu', f.targetId] : ['/icerik', f.targetId]">{{ f.kind === 'Topic' ? 'Konu' : 'İçerik' }} · {{ date(f.createdAt) }}</a>
            <button type="button" class="ghost" (click)="unfollow(f)">Takipten çıkar</button></li>
        } @empty { <li class="muted">Bir konuyu ya da içeriği "Takibe al" ile buraya ekleyebilirsin.</li> }</ul>
      </section>
      <section class="card" aria-labelledby="flagged">
        <h2 id="flagged">Gözden geçireceğin sorular</h2>
        <ul class="plain">@for (q of flagged(); track q.sessionId + q.index) {
          <li><a [routerLink]="['/test', q.sessionId, 'sonuc']">{{ q.index }}. soru</a> · {{ outcome(q.outcome) }}</li>
        } @empty { <li class="muted">Testte "Sonra bakacağım" dediğin sorular burada toplanır.</li> }</ul>
      </section>
      <section class="card" aria-labelledby="notes">
        <h2 id="notes">Notlarım</h2>
        <ul class="plain">@for (n of notes(); track n.id) {
          <li><a [routerLink]="['/icerik', n.itemId]">{{ n.text }}</a>@if (n.atSeconds !== null) { <span class="muted"> · {{ clock(n.atSeconds!) }}</span> }</li>
        } @empty { <li class="muted">İçeriklerde aldığın notlar burada görünür.</li> }</ul>
      </section>
    </div>`,
  changeDetection: ChangeDetectionStrategy.Eager,
  styles: [`.plain{list-style:none;padding:0;margin:0;display:grid;gap:8px}.plain li{display:flex;flex-wrap:wrap;gap:8px;align-items:center}`]
})
export class SavedPage {
  private readonly api = inject(LearningApi);
  readonly favorites = signal<Favorite[]>([]);
  readonly flagged = signal<FlaggedQuestion[]>([]);
  readonly notes = signal<Note[]>([]);
  readonly error = signal('');

  constructor() {
    forkJoin({ favorites: this.api.favorites(), flagged: this.api.flagged(), notes: this.api.notes() }).subscribe({
      next: r => { this.favorites.set(r.favorites); this.flagged.set(r.flagged); this.notes.set(r.notes); },
      error: e => this.error.set(problem(e, 'Takip listen yüklenemedi.'))
    });
  }

  unfollow(f: Favorite): void {
    this.api.removeFavorite(f.id).subscribe({ next: () => this.favorites.update(list => list.filter(x => x.id !== f.id)), error: e => this.error.set(problem(e)) });
  }
  date(value: string): string { return new Date(value).toLocaleDateString('tr-TR', { dateStyle: 'medium' }); }
  clock(seconds: number): string { return `${Math.floor(seconds / 60)}:${String(seconds % 60).padStart(2, '0')}`; }
  outcome(value: string): string { return ({ Correct: 'doğru', Wrong: 'yanlış', Empty: 'boş', Partial: 'kısmen doğru', Manual: 'değerlendirilecek' } as Record<string, string>)[value] ?? value; }
}
