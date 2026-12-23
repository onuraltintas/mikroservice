import { HttpErrorResponse } from '@angular/common/http';
import { Component, OnInit, computed, input, output, signal, ChangeDetectionStrategy } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { lastValueFrom } from 'rxjs';
import { coachingToaster } from '../src/app/features/coaching-portal/coaching-feedback';
import { educationLabel } from '../src/app/features/coaching-portal/coaching-education';
import { COACHING_BULK_MAX_PARENTS, COACHING_MESSAGE_MAX_LENGTH, CoachingMessageContact, CoachingMessagesApi } from './coaching-messages.api';

const collator = new Intl.Collator('tr-TR', { numeric: true });

/**
 * User decision 17.12.2026: a teacher or an institution writes the same text to several parents, chosen by the student's
 * grade, one by one, or both. Every parent gets it in their own conversation.
 */
@Component({
  selector: 'edu-coaching-bulk-message', standalone: true, imports: [FormsModule],
  template: `
    <section class="bulk" aria-labelledby="bulk-message-title">
      <h2 id="bulk-message-title">Velilere toplu mesaj</h2>
      <p>Her veli mesajı kendi yazışmasında alır; diğer alıcıları görmez. Yanıtlar size ayrı ayrı gelir.</p>
      @if (error()) { <p role="alert" class="error">{{ error() }}</p> }
      @if (result(); as text) {
        <p role="status"><strong>{{ text }}</strong></p>
        <div class="actions"><button type="button" class="primary" (click)="closed.emit(true)">Yazışmalara dön</button></div>
      } @else {
        @if (loading()) { <p role="status" class="muted">Veliler yükleniyor…</p> }
        @else if (parents().length) {
          <fieldset [disabled]="working()">
            <legend>Sınıf düzeyine göre seç</legend>
            <div class="grades">
              @for (group of groups(); track group.label) {
                <label><input type="checkbox" [checked]="group.selected === group.count" [indeterminate]="group.selected > 0 && group.selected < group.count" (change)="toggleGroup(group.label, $event)">
                  {{ group.label }} <small>({{ group.selected }}/{{ group.count }})</small></label>
              }
            </div>
          </fieldset>
          <fieldset [disabled]="working()">
            <legend>Veliler</legend>
            <label class="search" for="bulk-search">Veli veya öğrenci ara</label>
            <input id="bulk-search" type="search" name="search" [ngModel]="search()" (ngModelChange)="search.set($event)" autocomplete="off">
            <ul>
              @for (item of visible(); track key(item)) {
                <li><label><input type="checkbox" [checked]="selected().has(key(item))" (change)="toggle(item)">
                  <span>{{ item.name }} <small>{{ item.studentName }} velisi, {{ label(item) }}</small></span></label></li>
              } @empty { <li class="muted">Aramanıza uyan veli yok.</li> }
            </ul>
          </fieldset>
          <label for="bulk-body">Mesaj</label>
          <textarea id="bulk-body" name="body" rows="6" [(ngModel)]="body" [maxlength]="maxLength" [disabled]="working()"></textarea>
          <p class="muted" role="status">{{ recipients().length }} veli seçildi.@if (selected().size > recipients().length) { Birden fazla çocuğu seçili olan veliye mesaj bir kez gider. } {{ body.length }}/{{ maxLength }}</p>
          @if (recipients().length > maxParents) { <p class="error">Bir seferde en fazla {{ maxParents }} veliye yazabilirsiniz.</p> }
        } @else if (!error()) { <p class="muted">Yazabileceğiniz veli yok. Veli, öğrencinizin hesabına bağlanınca burada görünür.</p> }
        <div class="actions">
          @if (parents().length) { <button type="button" class="primary" [disabled]="!canSend()" (click)="send()">{{ working() ? 'Gönderiliyor…' : 'Gönder' }}</button> }
          <button type="button" class="secondary" [disabled]="working()" (click)="cancel()">Vazgeç</button>
        </div>
      }
    </section>`,
  changeDetection: ChangeDetectionStrategy.Eager,
  styles: [`:host{display:block}.bulk{display:grid;gap:12px;max-width:760px;padding:16px;border:1px solid var(--ui-border);border-radius:var(--coaching-radius-card,16px);background:var(--ui-surface);color:var(--ui-text)}
    h2,p{margin:0}h2{font-size:18px}.muted,small{color:var(--ui-text-muted)}.error{color:var(--ui-danger)}
    fieldset{display:grid;gap:8px;min-width:0;margin:0;padding:12px;border:1px solid var(--ui-border);border-radius:var(--coaching-radius-control,10px)}legend{padding:0 4px;font-weight:700}
    .grades{display:flex;flex-wrap:wrap;gap:4px 20px}.grades label,li label{display:flex;align-items:center;gap:8px;min-height:44px;cursor:pointer}
    input[type=checkbox]{flex:0 0 20px;width:20px;height:20px;accent-color:var(--ui-brand)}
    ul{list-style:none;margin:0;padding:0;max-height:320px;overflow-y:auto}li small{display:block}li span{min-width:0;overflow-wrap:anywhere}
    input[type=search],textarea{font:inherit;font-size:16px;width:100%;box-sizing:border-box;padding:10px 12px;border:1px solid var(--ui-border-strong);border-radius:var(--coaching-radius-control,10px);background:var(--ui-surface);color:var(--ui-text)}
    .actions{display:flex;flex-wrap:wrap;gap:8px}button{font:inherit;font-weight:700;min-height:44px;padding:0 18px;border-radius:999px;cursor:pointer}button:disabled{opacity:.55;cursor:default}
    .primary{border:0;background:var(--ui-brand);color:var(--ui-brand-contrast)}.secondary{border:1px solid var(--ui-border-strong);background:none;color:var(--ui-text)}`]
})
export class CoachingBulkMessageComponent implements OnInit {
  readonly api = input.required<CoachingMessagesApi>();
  /** True when something was sent. */
  readonly closed = output<boolean>();
  readonly maxLength = COACHING_MESSAGE_MAX_LENGTH;
  readonly maxParents = COACHING_BULK_MAX_PARENTS;
  readonly parents = signal<CoachingMessageContact[]>([]);
  readonly selected = signal<ReadonlySet<string>>(new Set());
  readonly search = signal('');
  readonly loading = signal(true);
  readonly working = signal(false);
  readonly error = signal<string | null>(null);
  readonly result = signal<string | null>(null);
  body = '';
  private readonly toaster = coachingToaster();
  /** The same text and parents keep their id, so trying again cannot reach a parent twice. */
  private attempt: { id: string; content: string } | null = null;

  readonly groups = computed(() => {
    const groups = new Map<string, { label: string; count: number; selected: number }>();
    for (const item of this.parents()) {
      const group = groups.get(this.label(item)) ?? { label: this.label(item), count: 0, selected: 0 };
      group.count++; if (this.selected().has(this.key(item))) group.selected++;
      groups.set(group.label, group);
    }
    return [...groups.values()].sort((a, b) => collator.compare(a.label, b.label));
  });
  readonly visible = computed(() => {
    const text = this.search().trim().toLocaleLowerCase('tr-TR');
    return text ? this.parents().filter(x => `${x.name} ${x.studentName}`.toLocaleLowerCase('tr-TR').includes(text)) : this.parents();
  });
  readonly recipients = computed(() => {
    const seen = new Set<string>();
    return this.parents().filter(x => this.selected().has(this.key(x)) && !seen.has(x.userId) && !!seen.add(x.userId))
      .map(x => ({ parentId: x.userId, studentId: x.studentId }));
  });

  async ngOnInit() {
    try { this.parents.set((await lastValueFrom(this.api().contacts())).filter(x => x.role === 'Parent')); }
    catch { this.error.set('Veliler yüklenemedi. Vazgeçip yeniden deneyin.'); }
    finally { this.loading.set(false); }
  }

  key(item: CoachingMessageContact) { return `${item.userId}|${item.studentId}`; }
  label(item: CoachingMessageContact) { return educationLabel(item.educationStatus, item.gradeLevel); }
  canSend() { return !this.working() && !!this.body.trim() && this.recipients().length > 0 && this.recipients().length <= this.maxParents; }

  toggle(item: CoachingMessageContact) {
    const next = new Set(this.selected()); const key = this.key(item);
    if (!next.delete(key)) next.add(key);
    this.selected.set(next);
  }
  toggleGroup(label: string, event: Event) {
    const checked = (event.target as HTMLInputElement).checked; const next = new Set(this.selected());
    for (const item of this.parents()) if (this.label(item) === label) { if (checked) next.add(this.key(item)); else next.delete(this.key(item)); }
    this.selected.set(next);
  }

  async cancel() {
    if (!this.body.trim() || await this.toaster.confirm('Yazdığınız mesaj gönderilmedi. Vazgeçmek istiyor musunuz?')) this.closed.emit(false);
  }

  async send() {
    if (!this.canSend()) return;
    const body = this.body.trim(); const recipients = this.recipients();
    if (!await this.toaster.confirm(`Bu mesaj ${recipients.length} veliye gönderilsin mi? Gönderilen mesaj geri alınamaz.`) || this.working()) return;
    const content = JSON.stringify([body, recipients]);
    if (this.attempt?.content !== content) this.attempt = { id: crypto.randomUUID(), content };
    this.working.set(true); this.error.set(null);
    try {
      const sent = await lastValueFrom(this.api().sendToParents(this.attempt.id, body, recipients));
      this.result.set(`Mesaj ${sent.sentCount} veliye gönderildi.` + (sent.skippedCount ? ` ${sent.skippedCount} veliye gönderilemedi, çünkü bağlantıları sona ermiş.` : ''));
    } catch (error) { this.error.set(bulkError(error)); }
    finally { this.working.set(false); }
  }
}

function bulkError(error: unknown): string {
  if (error instanceof HttpErrorResponse) {
    if (error.status === 403) return 'Velilere yazmak için yetkiniz yok.';
    if (error.status === 429) return 'Çok sık denediniz. Biraz bekleyip yeniden deneyin.';
    const body = error.error as { message?: string; detail?: string } | null;
    if (error.status === 400 && body && typeof body === 'object' && (body.message || body.detail)) return (body.message || body.detail)!;
  }
  return 'Mesajın herkese gittiği doğrulanamadı. Metni ve seçimi değiştirmeden yeniden deneyin; aynı veliye iki kez gitmez.';
}
