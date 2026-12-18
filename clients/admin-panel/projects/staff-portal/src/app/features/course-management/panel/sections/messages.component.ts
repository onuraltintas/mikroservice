import { Component, computed, effect, inject, signal, untracked } from '@angular/core';
import { FormsModule } from '@angular/forms';
import {
  CoursePanelApi, PanelConversation, PanelConversationDetail, PanelMessageTarget, PanelStudentRow
} from '../panel-api.service';
import { CoursePanelState, formatDateTime, problemText, sameStudentName } from '../panel-state';

export const MESSAGE_MAX = 4000;
const RELATION: Record<string, string> = { Mother: 'annesi', Father: 'babası', LegalGuardian: 'yasal vasisi', Parent: 'velisi', Other: 'yakını' };

/** "Ada'nın annesi Ayşe Yılmaz" style line for a conversation in the list. */
export function conversationTitle(item: Pick<PanelConversation, 'studentName' | 'guardianName'>): string {
  return `${item.guardianName} · ${item.studentName}`;
}

/** Who writes with the guardian on the institution's side. */
export function conversationSide(item: Pick<PanelConversation, 'kind' | 'teacherName'>): string {
  return item.kind === 'InstitutionGuardian' ? 'Kurum adına' : `Öğretmen: ${item.teacherName ?? 'Öğretmen'}`;
}

/** A guardian a message may be written to, with what stops it. */
export function targetText(target: PanelMessageTarget): string {
  const relation = RELATION[target.relationship] ?? 'velisi';
  return target.hasAccount ? `${target.name} (${relation})` : `${target.name} (${relation}) · hesabı yok, önce davet edin`;
}

/** "Okundu" under the last own message, once the other side has opened the conversation after it. */
export function readReceipt(detail: Pick<PanelConversationDetail, 'messages' | 'otherSideReadAt'>): string {
  const last = [...detail.messages].reverse().find(item => item.mine);
  if (!last) return '';
  return detail.otherSideReadAt && detail.otherSideReadAt >= last.sentAt ? 'Okundu' : 'Henüz okunmadı';
}

/**
 * Mesajlar (MaxKampüs veli planı, Aşama 5, 18.12.2026): a teacher writes with the guardians of their own students; the owner
 * writes on behalf of the institution and may read a teacher's conversation with a written reason, which both sides see.
 * Only guardians with a maxkampüs account can be written to.
 */
@Component({
  selector: 'course-messages-section',
  standalone: true,
  imports: [FormsModule],
  styleUrl: '../panel.scss',
  template: `
    <header class="page-head"><div><h1>Mesajlar</h1>
      <p>{{ state.isOwner() ? 'Velilerle kurum adına yazışın; öğretmenlerin veli yazışmalarını gerekçe yazarak inceleyebilirsiniz.' : 'Öğrencilerinizin velileriyle yazışın.' }}</p></div>
      @if (!state.readOnly()) { <button type="button" class="btn" (click)="startNew()">Yeni mesaj</button> }
    </header>
    @if (error()) { <p class="alert" role="alert">{{ error() }}</p> }
    <div class="row">
      <section class="card side" aria-labelledby="conversation-list-title" style="flex: 0 1 340px">
        <div class="card-head"><h2 id="conversation-list-title">Yazışmalar</h2></div>
        <ul class="conversations">
          @for (item of conversations(); track item.id) {
            <li><button type="button" class="conversation" [class.active]="selectedId() === item.id" (click)="open(item)">
              <strong>{{ title(item) }}</strong>
              <span class="muted">{{ side(item) }} · {{ dateTime(item.lastMessageAt) }}</span>
              @if (item.unread) { <span class="badge ok">Yeni</span> }
              @if (item.reviewOnly) { <span class="badge">İncelemeyle açılır</span> }
            </button></li>
          } @empty { <li class="muted" style="padding: 12px 0">Henüz yazışma yok.</li> }
        </ul>
      </section>

      <section class="card card-pad grow stack" style="gap: 14px" aria-live="polite">
        @if (composing()) {
          <h2>Yeni mesaj</h2>
          <label class="field">Öğrenci<input [ngModel]="studentName()" (ngModelChange)="findStudents($event)" list="message-students"
            autocomplete="off" placeholder="Adını yazın">
            <datalist id="message-students">@for (student of studentOptions(); track student.id) { <option [value]="student.displayName"></option> }</datalist></label>
          @if (targets().length) {
            <label class="field">Veli<select [ngModel]="guardianId()" (ngModelChange)="guardianId.set($event)">
              <option [ngValue]="''" disabled>Veli seçin</option>
              @for (target of targets(); track target.guardianId) {
                <option [ngValue]="target.guardianId" [disabled]="!target.hasAccount">{{ targetText(target) }}</option>
              }</select></label>
            @if (canChooseKind()) {
              <label class="field">Kimin adına<select [ngModel]="kind()" (ngModelChange)="kind.set($event)">
                <option [ngValue]="2">Kurum adına</option><option [ngValue]="1">Öğretmeni olarak</option></select></label>
            }
          } @else if (studentId() && targetsLoaded()) {
            <p class="muted">Bu öğrencinin kayıtlı velisi yok.</p>
          }
          @if (noAccount()) { <p class="muted">Hesabı olmayan veliye mesaj yazılamaz. Önce Öğrenciler bölümünden veliye hesap daveti gönderin.</p> }
          <label class="field">Mesaj<textarea [(ngModel)]="body" [maxlength]="max" rows="6"></textarea>
            <span class="hint">{{ body.length }} / {{ max }} karakter</span></label>
          <div class="actions">
            <button type="button" class="btn" (click)="startConversation()" [disabled]="busy() || !guardianId() || !body.trim()">Gönder</button>
            <button type="button" class="btn-secondary" (click)="composing.set(false)">Vazgeç</button>
          </div>
        } @else if (selected(); as item) {
          <div class="card-head" style="padding: 0"><div><h2>{{ title(item) }}</h2><span class="muted">{{ side(item) }}</span></div></div>
          @if (detail(); as open) {
            @if (open.reviews.length) {
              <ul class="reviews">
                @for (review of open.reviews; track $index) {
                  <li class="muted">{{ review.viewerName }} bu yazışmayı {{ dateTime(review.accessedAt) }} tarihinde inceledi@if (review.reason) {: {{ review.reason }}}.</li>
                }
              </ul>
            }
            <ol class="thread">
              @for (message of open.messages; track message.id) {
                <li [class.mine]="message.mine"><span class="muted">{{ message.senderName }} · {{ dateTime(message.sentAt) }}</span>
                  <p>{{ message.body }}</p></li>
              }
            </ol>
            @if (receipt(open); as text) { <p class="muted" style="margin: 0; text-align: right">{{ text }}</p> }
            @if (open.canWrite && !state.readOnly()) {
              <label class="field">Yanıt<textarea [(ngModel)]="reply" [maxlength]="max" rows="4"></textarea>
                <span class="hint">{{ reply.length }} / {{ max }} karakter</span></label>
              <div class="actions"><button type="button" class="btn" (click)="send()" [disabled]="busy() || !reply.trim()">Gönder</button></div>
            } @else if (!open.canWrite && !item.reviewOnly) {
              <p class="muted">Bu öğrenciye artık ders vermediğiniz için yazışmaya yazamazsınız.</p>
            }
          } @else if (item.reviewOnly) {
            <p>Bu yazışma öğretmen ile veli arasındadır. Okumak için gerekçe yazın; incelemeniz ve gerekçeniz öğretmene, incelediğiniz ise veliye gösterilir.</p>
            <label class="field">İnceleme gerekçesi<textarea [(ngModel)]="reason" maxlength="500" rows="3"
              placeholder="Örneğin: Velinin şikâyeti üzerine yazışmayı inceliyorum."></textarea>
              <span class="hint">10–500 karakter</span></label>
            <div class="actions"><button type="button" class="btn" (click)="review()" [disabled]="busy() || reason.trim().length < 10">İncele</button></div>
          }
        } @else {
          <p class="muted">Soldan bir yazışma seçin ya da yeni mesaj yazın.</p>
        }
      </section>
    </div>
  `,
  styles: [`
    .conversations { list-style: none; margin: 0; padding: 0 12px 12px; }
    .conversation { display: flex; flex-wrap: wrap; gap: 4px 8px; width: 100%; text-align: left; background: none; border: 0;
      border-top: 1px solid var(--ds-line, #D6DAE0); padding: 10px 8px; cursor: pointer; font: inherit; color: inherit; min-height: 44px; }
    .conversation strong { flex: 1 1 100%; }
    .conversation.active { background: var(--ds-surface-2, #F1F3F6); }
    .thread { list-style: none; margin: 0; padding: 0; display: flex; flex-direction: column; gap: 10px; max-height: 480px; overflow-y: auto; }
    .thread li { align-self: flex-start; max-width: 80%; background: var(--ds-surface-2, #F1F3F6); border-radius: 10px; padding: 8px 12px; }
    .thread li.mine { align-self: flex-end; background: var(--ds-primary-soft, #E6EEF9); }
    .thread p { margin: 4px 0 0; white-space: pre-line; overflow-wrap: anywhere; }
    .reviews { margin: 0; padding-left: 18px; font-size: 14px; }
  `]
})
export class MessagesSectionComponent {
  readonly state = inject(CoursePanelState);
  private readonly api = inject(CoursePanelApi);

  readonly max = MESSAGE_MAX;
  readonly dateTime = formatDateTime;
  readonly title = conversationTitle;
  readonly side = conversationSide;
  readonly targetText = targetText;
  readonly receipt = readReceipt;

  readonly conversations = signal<PanelConversation[]>([]);
  readonly selectedId = signal('');
  readonly selected = computed(() => this.conversations().find(item => item.id === this.selectedId()) ?? null);
  readonly detail = signal<PanelConversationDetail | null>(null);
  readonly composing = signal(false);
  readonly studentName = signal('');
  readonly studentId = signal('');
  readonly studentOptions = signal<PanelStudentRow[]>([]);
  readonly targets = signal<PanelMessageTarget[]>([]);
  readonly targetsLoaded = signal(false);
  readonly guardianId = signal('');
  readonly kind = signal<1 | 2>(1);
  readonly busy = signal(false);
  readonly error = signal('');
  readonly canChooseKind = computed(() => this.targets().some(item => item.asTeacher) && this.targets().some(item => item.asInstitution));
  readonly noAccount = computed(() => this.targets().length > 0 && this.targets().every(item => !item.hasAccount));
  body = '';
  reply = '';
  reason = '';

  constructor() {
    effect(() => {
      this.state.id(); this.state.version();
      untracked(() => void this.load());
    });
  }

  async load(): Promise<void> {
    try {
      this.conversations.set(await this.api.conversations(this.state.id()));
    } catch (error) { this.error.set(problemText(error, 'Yazışmalar yüklenemedi.')); }
  }

  startNew(): void {
    this.composing.set(true);
    this.selectedId.set('');
    this.detail.set(null);
    this.studentName.set(''); this.studentId.set(''); this.targets.set([]); this.targetsLoaded.set(false); this.guardianId.set('');
    this.body = '';
    this.error.set('');
  }

  async open(item: PanelConversation): Promise<void> {
    this.composing.set(false);
    this.selectedId.set(item.id);
    this.detail.set(null);
    this.reply = ''; this.reason = ''; this.error.set('');
    if (item.reviewOnly) return;
    try {
      this.show(await this.api.conversation(this.state.id(), item.id));
    } catch (error) { this.error.set(problemText(error, 'Yazışma açılamadı.')); }
  }

  async findStudents(text: string): Promise<void> {
    this.studentName.set(text);
    const match = sameStudentName(this.studentOptions(), text);
    if (match) { await this.pickStudent(match.id); return; }
    if (text.trim().length < 2) return;
    try {
      this.studentOptions.set((await this.api.searchStudents(this.state.id(), { q: text.trim(), take: 20, status: 'active' })).items);
    } catch { return; }
    const found = this.studentName() === text ? sameStudentName(this.studentOptions(), text) : undefined;
    if (found) await this.pickStudent(found.id);
  }

  private async pickStudent(id: string): Promise<void> {
    if (this.studentId() === id) return;
    this.studentId.set(id);
    this.targets.set([]); this.targetsLoaded.set(false); this.guardianId.set('');
    try {
      const targets = await this.api.messageTargets(this.state.id(), id);
      this.targets.set(targets);
      this.kind.set(targets.some(item => item.asTeacher) ? 1 : 2);
      const writable = targets.filter(item => item.hasAccount);
      if (writable.length === 1) this.guardianId.set(writable[0].guardianId);
    } catch (error) { this.error.set(problemText(error, 'Bu öğrencinin velilerine yazamazsınız.')); }
    finally { this.targetsLoaded.set(true); }
  }

  async startConversation(): Promise<void> {
    const kind = this.canChooseKind() ? this.kind() : this.targets().some(item => item.asTeacher) ? 1 : 2;
    await this.run(async () => {
      const detail = await this.api.startConversation(this.state.id(), { id: crypto.randomUUID(), messageId: crypto.randomUUID(),
        studentId: this.studentId(), guardianId: this.guardianId(), kind, body: this.body });
      this.composing.set(false);
      this.body = '';
      await this.load();
      this.selectedId.set(detail.conversation.id);
      this.show(detail);
    });
  }

  async send(): Promise<void> {
    await this.run(async () => {
      this.show(await this.api.sendMessage(this.state.id(), this.selectedId(), this.reply));
      this.reply = '';
      await this.load();
    });
  }

  async review(): Promise<void> {
    await this.run(async () => {
      this.show(await this.api.reviewConversation(this.state.id(), this.selectedId(), this.reason.trim()));
      this.reason = '';
    });
  }

  private show(detail: PanelConversationDetail): void {
    this.detail.set(detail);
    this.conversations.update(list => list.map(item => item.id === detail.conversation.id ? { ...detail.conversation, unread: false } : item));
  }

  private async run(action: () => Promise<void>): Promise<void> {
    this.busy.set(true);
    this.error.set('');
    try { await action(); } catch (error) { this.error.set(problemText(error)); } finally { this.busy.set(false); }
  }
}
