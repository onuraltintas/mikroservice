import { Component, DestroyRef, computed, effect, inject, input, signal, ChangeDetectionStrategy } from '@angular/core';
import { Router, RouterLink } from '@angular/router';
import { LearningApi, TestSession } from '../learning-api';
import { QuestionPlayerComponent, Responses } from '../question-player';
import { problem } from '../session';

/** Test: one question at a time, answers saved as the student goes, the time left, and a checked submit. */
@Component({
  selector: 'mo-test', standalone: true, imports: [RouterLink, QuestionPlayerComponent],
  template: `@if (session(); as s) {
      <nav class="crumbs" aria-label="Konum"><a [routerLink]="['/konu', s.topicId]">Konuya dön</a></nav>
      <div class="row head"><h1>{{ kindName(s.kind) }}</h1><span class="spacer"></span>
        @if (left() !== null) { <span class="chip" [class.warn]="(left() ?? 0) < 300" role="timer" aria-live="off">Kalan süre {{ clock(left() ?? 0) }}</span> }
        <span class="muted">{{ answered() }} / {{ s.questions.length }} cevaplandı</span></div>
      @if (error()) { <p class="alert" role="alert">{{ error() }}</p> }
      <nav class="dots" aria-label="Sorular">
        @for (q of s.questions; track q.index; let i = $index) {
          <button type="button" [class.current]="i === current()" [class.done]="isAnswered(q.index)" [class.flag]="flags()[q.index]"
            (click)="current.set(i)" [attr.aria-current]="i === current() ? 'step' : null"
            [attr.aria-label]="(i + 1) + '. soru' + (isAnswered(q.index) ? ', cevaplandı' : '') + (flags()[q.index] ? ', işaretli' : '')">{{ i + 1 }}</button>
        }
      </nav>
      @if (question(); as q) {
        <section class="card reveal" [attr.aria-label]="(current() + 1) + '. soru'">
          <div class="row"><h2>{{ current() + 1 }}. soru</h2><span class="spacer"></span>
            <button type="button" (click)="toggleFlag(q.index)" [attr.aria-pressed]="!!flags()[q.index]">{{ flags()[q.index] ? 'İşareti kaldır' : 'Sonra bakacağım' }}</button></div>
          <mo-question [value]="q.body" [responses]="responses()[q.index] ?? {}" [key]="'q' + q.index" [resolve]="resolverFor(q.index)"
            (changed)="answer(q.index, $event)" />
          <div class="row nav"><button type="button" (click)="current.set(current() - 1)" [disabled]="current() === 0">Önceki soru</button>
            <span class="spacer"></span>
            @if (current() < s.questions.length - 1) { <button type="button" class="primary" (click)="current.set(current() + 1)">Sonraki soru</button> }
            @else { <button type="button" class="primary" (click)="confirming.set(true)">Testi bitir</button> }</div>
        </section>
      }
      @if (confirming()) {
        <section class="card confirm" role="alertdialog" aria-labelledby="confirm-title" aria-describedby="confirm-text">
          <h2 id="confirm-title">Testi teslim edeyim mi?</h2>
          <p id="confirm-text">{{ s.questions.length - answered() }} soru boş. Teslim ettikten sonra cevapları değiştiremezsin.</p>
          <div class="row"><button type="button" (click)="confirming.set(false)">Teste dön</button>
            <button type="button" class="primary" (click)="submit()" [disabled]="busy()">{{ busy() ? 'Teslim ediliyor…' : 'Teslim et' }}</button></div>
        </section>
      }
    } @else if (error()) { <p class="alert" role="alert">{{ error() }}</p> } @else { <p class="muted" role="status">Test yükleniyor…</p> }`,
  changeDetection: ChangeDetectionStrategy.Eager,
  styles: [`.head h1{margin:0}.dots{display:flex;flex-wrap:wrap;gap:6px;margin:16px 0}
    .dots button{min-width:44px;padding:8px;justify-content:center}.dots .done{background:var(--ds-soft);border-color:var(--ds-primary)}
    .dots .current{outline:3px solid var(--ds-primary);outline-offset:1px}.dots .flag{box-shadow:inset 0 -4px 0 var(--ds-accent)}
    .nav{margin-top:20px}.confirm{margin-top:16px;border-color:var(--ds-primary)}`]
})
export class TestPage {
  private readonly api = inject(LearningApi);
  private readonly router = inject(Router);
  private readonly destroyRef = inject(DestroyRef);
  readonly id = input.required<string>();
  readonly session = signal<TestSession | null>(null);
  readonly current = signal(0);
  readonly responses = signal<Partial<Record<number, Responses>>>({});
  readonly flags = signal<Record<number, boolean>>({});
  readonly confirming = signal(false);
  readonly busy = signal(false);
  readonly error = signal('');
  readonly now = signal(Date.now());
  private readonly pending = new Map<number, ReturnType<typeof setTimeout>>();
  private readonly shownAt = new Map<number, number>();

  readonly question = computed(() => this.session()?.questions[this.current()] ?? null);
  readonly answered = computed(() => (this.session()?.questions ?? []).filter(q => this.isAnswered(q.index)).length);
  readonly left = computed(() => {
    const deadline = this.session()?.deadlineAt;
    return deadline ? Math.max(0, Math.floor((new Date(deadline).getTime() - this.now()) / 1000)) : null;
  });

  constructor() {
    effect(() => {
      const id = this.id();
      this.api.test(id).subscribe({
        next: s => {
          if (s.status === 'Submitted') { void this.router.navigate(['/test', id, 'sonuc'], { replaceUrl: true }); return; }
          this.session.set(s);
          this.responses.set(Object.fromEntries(s.questions.map(q => [q.index, q.response?.parts ?? {}])));
          this.flags.set(Object.fromEntries(s.questions.map(q => [q.index, q.flagged])));
        },
        error: e => this.error.set(problem(e, 'Test açılamadı.'))
      });
    });
    effect(() => { const q = this.question(); if (q && !this.shownAt.has(q.index)) this.shownAt.set(q.index, Date.now()); });
    const tick = setInterval(() => {
      this.now.set(Date.now());
      if (this.left() === 0 && !this.busy() && this.session()) this.submit();
    }, 1000);
    this.destroyRef.onDestroy(() => { clearInterval(tick); for (const [index] of this.pending) this.flush(index); });
  }

  kindName(kind: string): string { return ({ TopicTest: 'Konu testi', Practice: 'Alıştırma', PastQuestions: 'Çıkmış sorular', Adaptive: 'Sana göre sorular' } as Record<string, string>)[kind] ?? 'Test'; }
  clock(seconds: number): string { return `${Math.floor(seconds / 60)}:${String(seconds % 60).padStart(2, '0')}`; }
  isAnswered(index: number): boolean { return Object.keys(this.responses()[index] ?? {}).length > 0; }

  resolverFor(index: number) {
    const links = new Map((this.session()?.questions.find(q => q.index === index)?.media ?? []).map(link => [link.assetId, link.url]));
    return (assetId: string) => links.has(assetId) ? Promise.resolve(links.get(assetId)!) : Promise.reject(new Error('missing'));
  }

  answer(index: number, parts: Responses): void {
    this.responses.update(all => ({ ...all, [index]: parts }));
    clearTimeout(this.pending.get(index));
    this.pending.set(index, setTimeout(() => this.flush(index), 600));
  }

  toggleFlag(index: number): void {
    const flagged = !this.flags()[index];
    this.flags.update(all => ({ ...all, [index]: flagged }));
    this.api.answer(this.id(), index, { flagged }).subscribe({ error: e => this.error.set(problem(e)) });
  }

  submit(): void {
    this.busy.set(true); this.error.set('');
    for (const [index] of this.pending) this.flush(index);
    // The last answers are sent first; submit waits a moment so they arrive before it.
    setTimeout(() => this.api.submit(this.id()).subscribe({
      next: () => void this.router.navigate(['/test', this.id(), 'sonuc'], { replaceUrl: true }),
      error: e => { this.busy.set(false); this.error.set(problem(e, 'Test teslim edilemedi. Yeniden dene.')); }
    }), 400);
  }

  private flush(index: number): void {
    clearTimeout(this.pending.get(index));
    this.pending.delete(index);
    const parts = this.responses()[index] ?? {};
    const durationMs = Date.now() - (this.shownAt.get(index) ?? Date.now());
    this.api.answer(this.id(), index, { response: Object.keys(parts).length ? { parts } : null, durationMs }).subscribe({
      error: e => this.error.set(problem(e, 'Cevabın kaydedilemedi. Bağlantını denetle.'))
    });
  }
}
