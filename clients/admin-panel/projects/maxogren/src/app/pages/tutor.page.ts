import { Component, ElementRef, effect, inject, input, signal, viewChild, ChangeDetectionStrategy } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { problem } from '../session';
import { TutorApi, TutorError, TutorStarted } from '../tutor-api';

interface Line { who: 'me' | 'helper'; text: string; blocked?: boolean; streaming?: boolean }

/**
 * ADR-005 A4: Çalışma yardımcısı. A conversation about one topic. Nothing starts before the student reads the notice and
 * consents (the text is the lawyer's draft, docs/legal/YAPAY_ZEKA_YASAL_TASLAKLAR_2026-12-09.md). The reply arrives piece
 * by piece; a message moderation stopped shows the safe text as it is; a reply that breaks off is removed and can be asked again.
 */
@Component({
  selector: 'mo-tutor', standalone: true, imports: [FormsModule, RouterLink],
  template: `<nav class="crumbs" aria-label="Konum">@if (id()) { <a [routerLink]="['/konu', id()]">Konuya dön</a> } @else { <a routerLink="/derslerim">Derslerim</a> }</nav>
    <h1>Çalışma yardımcısı</h1>
    @if (error()) { <p class="alert" role="alert">{{ error() }}</p> }
    @if (!api.status()) { <p class="muted" role="status">Yükleniyor…</p> }
    @else if (!api.enabled() || unavailable()) {
      <p class="card empty" data-testid="tutor-unavailable">Çalışma yardımcısı şu an kullanılamıyor. Biraz sonra yeniden dene.</p>
    }
    @else if (!api.status()!.consented) {
      <section class="card notice" aria-labelledby="notice-title" data-testid="tutor-consent">
        <h2 id="notice-title">Başlamadan önce</h2>
        <p>Çalışma yardımcısı bir yapay zekâ modelidir. Konuyu anlamana yardım eder, yanıtı doğrudan vermek yerine seni düşündürür. Yanılabilir; emin olmadığında öğretmenine sor.</p>
        <h3>Yazdıkların nasıl işlenir?</h3>
        <ul>
          <li>Yazdığın iletiler ve çalıştığın konu işlenir. Adın, iletişim bilgilerin ve kimlik numaran modele gönderilmez; iletinde geçen bu tür bilgiler gönderilmeden önce gizlenir.</li>
          <li>İletilerin öncelikle ONAL'ın Türkiye'deki kendi sunucusunda çalışan modelle işlenir. Kurumunun tercihine göre gizlenmiş metinler yurt dışındaki yapay zekâ hizmet sağlayıcılarına aktarılabilir.</li>
          <li>Konuşma kayıtları en fazla 90 gün, zararlı içerik uyarısı alan konuşmalar en fazla 1 yıl saklanır. Hesabını sildiğinde hemen silinir.</li>
          <li>Kayıtları yalnız platform yöneticisi ve içerik editörleri (adın ve kurumun olmadan) görebilir; her bakış kaydedilir. Öğretmenin, velin ve kurum yöneticin konuşmanın içeriğini görmez.</li>
          <li>Sağlık, din gibi özel bilgilerini ve başkalarının kişisel bilgilerini yazma.</li>
        </ul>
        <p class="muted">Ayrıntılar KVKK aydınlatma metninin "Yapay zekâ destekli işlemler" bölümündedir. Onayını dilediğin zaman bu sayfadan geri alabilirsin.</p>
        <label class="check"><input type="checkbox" name="agree" [(ngModel)]="agree"> Okudum; yazdıklarımın bu şekilde işlenmesine onay veriyorum.</label>
        <div><button type="button" class="primary" [disabled]="!agree || busy()" (click)="consent()">Onayla ve başla</button></div>
      </section>
    }
    @else if (!id()) {
      <p class="card empty">Yardımcıyı bir konu sayfasından açarsın: konuyu seç, "Çalışma yardımcısına sor" düğmesine bas.
        <br><a class="button primary" routerLink="/derslerim">Derslerime git</a></p>
      <p><button type="button" class="ghost" (click)="withdraw()">Onayımı geri al</button></p>
    }
    @else {
      @if (started(); as s) { <p class="lead">Konu: {{ s.topicName }}</p> }
      <div class="card chat">
        <ol class="lines" #lines aria-live="polite" aria-label="Konuşma">
          @for (line of conversation(); track $index) {
            <li [class.me]="line.who === 'me'" [class.blocked]="line.blocked"><span class="who">{{ line.who === 'me' ? 'Sen' : 'Yardımcı' }}</span>
              <span class="text">{{ line.text }}@if (line.streaming) { <span class="muted"> …</span> }</span></li>
          } @empty { <li class="muted">Bu konuda takıldığın yeri yaz. Örneğin: "Paydaları neden eşitliyoruz?"</li> }
        </ol>
        @if (retry()) { <p class="alert" role="alert">Yanıt yarıda kesildi. <button type="button" (click)="send(retry()!)">Yeniden dene</button></p> }
        <form (ngSubmit)="send(text)" class="row ask">
          <label class="grow">İletin<textarea name="text" rows="2" maxlength="2000" [(ngModel)]="text" [disabled]="busy() || !started()" (keydown.enter)="enter($event)"></textarea></label>
          <button type="submit" class="primary" [disabled]="busy() || !started() || !text.trim()">{{ busy() ? 'Yanıt yazılıyor…' : 'Gönder' }}</button>
        </form>
      </div>
      <p class="muted">Yapay zekâ yanılabilir. Konuşmalar en fazla 90 gün saklanır. <button type="button" class="ghost" (click)="withdraw()">Onayımı geri al</button></p>
    }`,
  changeDetection: ChangeDetectionStrategy.Eager,
  styles: [`.notice{display:grid;gap:8px;max-width:760px}.notice ul{margin:0;padding-left:20px;display:grid;gap:6px}
    .check{display:flex;gap:10px;align-items:flex-start;font-weight:500}.check input{width:auto;min-height:0;margin-top:4px}
    .chat{display:grid;gap:12px;max-width:820px}.lines{list-style:none;margin:0;padding:0;display:grid;gap:10px;max-height:55vh;overflow:auto}
    .lines li{display:grid;gap:2px;padding:10px 12px;border-radius:var(--ds-radius-control);background:var(--ds-soft);font-size:18px;line-height:1.6;white-space:pre-wrap;overflow-wrap:anywhere}
    .lines li.me{background:transparent;border:1px solid var(--ds-line)}.lines li.blocked{border-left:4px solid var(--ds-accent)}
    .lines li.muted{background:transparent;font-size:16px}.who{font-size:14px;font-weight:600;color:var(--ds-muted)}
    .ask{align-items:end}.grow{flex:1;min-width:14rem}`]
})
export class TutorPage {
  readonly api = inject(TutorApi);
  /** The topic the conversation is about (/yardimci/:id). */
  readonly id = input<string | undefined>();
  readonly started = signal<TutorStarted | null>(null);
  readonly conversation = signal<Line[]>([]);
  readonly busy = signal(false);
  readonly error = signal('');
  readonly unavailable = signal(false);
  readonly retry = signal<string | null>(null);
  private readonly lines = viewChild<ElementRef<HTMLElement>>('lines');
  agree = false; text = '';

  constructor() {
    this.api.load().subscribe({ error: e => this.error.set(problem(e, 'Çalışma yardımcısı açılamadı.')) });
    effect(() => { if (this.api.status()?.consented && this.api.enabled() && this.id() && !this.started()) this.begin(this.id()!); });
  }

  consent(): void {
    this.busy.set(true); this.error.set('');
    this.api.consent(this.api.status()!.consentVersion).subscribe({ next: () => this.busy.set(false), error: e => { this.busy.set(false); this.error.set(problem(e, 'Onayın kaydedilemedi.')); } });
  }

  withdraw(): void {
    this.api.withdraw().subscribe({ next: () => { this.started.set(null); this.conversation.set([]); this.agree = false; }, error: e => this.error.set(problem(e)) });
  }

  enter(event: Event): void {
    if ((event as KeyboardEvent).shiftKey) return;
    event.preventDefault(); this.send(this.text);
  }

  async send(value: string): Promise<void> {
    const text = value.trim(); const started = this.started();
    if (!text || !started || this.busy()) return;
    this.busy.set(true); this.error.set(''); this.retry.set(null);
    if (this.text.trim() === text) this.text = '';
    // A retried message is already on the screen.
    const shown = this.conversation();
    if (!(shown.at(-1)?.who === 'me' && shown.at(-1)?.text === text)) this.conversation.update(all => [...all, { who: 'me', text }]);
    this.conversation.update(all => [...all, { who: 'helper', text: '', streaming: true }]);
    const last = (change: (line: Line) => Line) => this.conversation.update(all => [...all.slice(0, -1), change(all.at(-1)!)]);
    try {
      const reply = await this.api.say(started.conversationId, text, piece => { last(line => ({ ...line, text: line.text + piece })); this.scroll(); });
      // The whole reply replaces the pieces: a stopped message has no pieces, only the safe text.
      last(() => ({ who: 'helper', text: reply.reply, blocked: reply.blocked }));
    } catch (e) {
      // The half reply is removed whatever went wrong.
      this.conversation.update(all => all.slice(0, -1));
      const failure = e instanceof TutorError ? e : new TutorError('Learning.TutorFailed', 'Çalışma yardımcısı yanıt veremedi. Biraz sonra yeniden dene.');
      if (failure.code === 'Learning.TutorBroken') this.retry.set(text);
      else if (failure.code === 'Learning.TutorUnavailable') this.unavailable.set(true);
      else if (failure.code === 'Learning.TutorConsent') this.api.load().subscribe();
      else this.error.set(failure.message);
    } finally { this.busy.set(false); this.scroll(); }
  }

  private begin(topicId: string): void {
    this.api.start(topicId).subscribe({
      next: s => this.started.set(s),
      error: e => {
        const code = (e as { error?: { code?: string } })?.error?.code;
        if (code === 'Learning.TutorUnavailable') this.unavailable.set(true);
        else this.error.set(problem(e, 'Bu konuda çalışma yardımcısı açılamadı.'));
      }
    });
  }

  private scroll(): void { queueMicrotask(() => { const box = this.lines()?.nativeElement; if (box) box.scrollTop = box.scrollHeight; }); }
}
