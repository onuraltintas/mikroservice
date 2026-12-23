import { Component, EventEmitter, Input, OnInit, Output, computed, inject, signal, ChangeDetectionStrategy } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { HttpErrorResponse } from '@angular/common/http';
import {
  GuardianChild, GuardianConversation, GuardianConversationDetail, GuardianMessageTarget, MaxkampusApi, MessageAttachment
} from '../core/api';
import { problemCode, problemText } from '../core/problem';

export const MESSAGE_MAX = 4000;

const MESSAGE_PROBLEMS: Record<string, string> = {
  'Message.InvalidBody': 'Mesaj boş olamaz ve en fazla 4000 karakter olabilir.',
  'Message.RateLimited': 'Bir saatte en fazla 60 mesaj gönderebilirsiniz; biraz sonra yeniden deneyin.',
  'Message.RequestConflict': 'Mesaj iki kez gönderilmeye çalışıldı; sayfayı yenileyin.',
  'Message.UnsupportedFile': 'Yalnızca PDF, JPG veya PNG dosyası gönderebilirsiniz.',
  'AssignmentAttachment.Rejected': 'Dosya güvenlik taramasından geçemedi; gönderilmedi.',
  'AssignmentAttachment.InvalidFile': 'Dosya bozuk ya da uzantısıyla uyuşmuyor.'
};

/** Files a message may carry (veli planı Aşama 6): what the server accepts. */
export const FILE_ACCEPT = '.pdf,.jpg,.jpeg,.png';
export const FILE_MAX_BYTES = 10 * 1024 * 1024;

/** Why a file cannot be sent, checked before upload; empty when it can. */
export function fileCheck(file: Pick<File, 'name' | 'size'>): string {
  if (!/\.(pdf|jpe?g|png)$/i.test(file.name)) return MESSAGE_PROBLEMS['Message.UnsupportedFile'];
  if (file.size > FILE_MAX_BYTES) return 'Dosya en fazla 10 MB olabilir.';
  return '';
}

/** "dosya.pdf · 240 KB" */
export function fileLabel(file: Pick<MessageAttachment, 'fileName' | 'sizeBytes'>): string {
  const size = file.sizeBytes >= 1024 * 1024 ? `${(file.sizeBytes / 1024 / 1024).toLocaleString('tr-TR', { maximumFractionDigits: 1 })} MB`
    : `${Math.max(1, Math.round(file.sizeBytes / 1024))} KB`;
  return `${file.fileName} · ${size}`;
}

/** The message for a failed request, in the guardian's words. */
export function messageProblem(error: unknown, fallback: string): string {
  if (error instanceof HttpErrorResponse && error.status === 413) return 'Dosya en fazla 10 MB olabilir.';
  if (error instanceof HttpErrorResponse && error.status === 503) return 'Dosya şu an gönderilemiyor; biraz sonra yeniden deneyin.';
  const code = problemCode(error);
  return (code && MESSAGE_PROBLEMS[code]) || problemText(error, fallback);
}

/** Who the guardian writes with: the institution, or a named teacher. */
export function counterpartText(item: Pick<GuardianConversation, 'kind' | 'workspaceName' | 'teacherName'>): string {
  return item.kind === 'InstitutionGuardian' ? item.workspaceName : `${item.teacherName ?? 'Öğretmen'} (öğretmen)`;
}

/** "Kurum" or "Öğretmen" in the target list. */
export function targetLabel(target: GuardianMessageTarget): string {
  return target.kind === 'InstitutionGuardian' ? `${target.name} (kurum)` : `${target.name} (öğretmen)`;
}

/** Read receipt under the guardian's last message. */
export function guardianReadReceipt(detail: Pick<GuardianConversationDetail, 'messages' | 'otherSideReadAt'>): string {
  const last = [...detail.messages].reverse().find(item => item.mine);
  if (!last) return '';
  return detail.otherSideReadAt && detail.otherSideReadAt >= last.sentAt ? 'Okundu' : 'Henüz okunmadı';
}

/** "18 Aralık, 14:05" in Turkey's time. */
export function messageTime(value: string): string {
  return new Intl.DateTimeFormat('tr-TR', { timeZone: 'Europe/Istanbul', day: 'numeric', month: 'long', hour: '2-digit', minute: '2-digit' })
    .format(new Date(value));
}

/**
 * The guardian's conversations (veli planı Aşama 5, 18.12.2026): with the institution or a teacher of one child. When the
 * institution reads a teacher's conversation, the guardian sees that and when.
 */
@Component({
  selector: 'mk-guardian-messages',
  standalone: true,
  imports: [FormsModule],
  template: `
    @if (error()) { <p class="ds-alert" role="alert">{{ error() }}</p> }
    @if (composing()) {
      <section class="box stack" aria-labelledby="new-message-title">
        <h2 id="new-message-title">Yeni mesaj</h2>
        <label class="field">Öğrenci
          <select [ngModel]="studentId()" (ngModelChange)="pickChild($event)">
            <option [ngValue]="''" disabled>Seçin</option>
            @for (child of children; track child.studentId) { <option [ngValue]="child.studentId">{{ child.studentName }} · {{ child.workspaceName }}</option> }
          </select></label>
        @if (targets().length) {
          <label class="field">Kime
            <select [ngModel]="targetIndex()" (ngModelChange)="targetIndex.set($event)">
              @for (target of targets(); track $index) { <option [ngValue]="$index">{{ label(target) }}</option> }
            </select></label>
        }
        <label class="field">Mesaj<textarea [(ngModel)]="body" [maxlength]="max" rows="6"></textarea>
          <span class="mk-muted small">{{ body.length }} / {{ max }} karakter</span></label>
        <div class="actions">
          <button type="button" class="ds-btn ds-btn-primary" (click)="start()" [disabled]="busy() || !targets().length || !body.trim()">Gönder</button>
          <button type="button" class="ds-btn" (click)="composing.set(false)">Vazgeç</button>
        </div>
      </section>
    } @else if (detail(); as open) {
      <section class="box stack" [attr.aria-label]="counterpart(open.conversation)">
        <button type="button" class="link" (click)="close()">‹ Tüm mesajlar</button>
        <h2>{{ counterpart(open.conversation) }}</h2>
        <p class="mk-muted small" style="margin: 0">{{ open.conversation.studentName }} hakkında</p>
        @for (review of open.reviews; track $index) {
          <p class="mk-muted small" style="margin: 0">{{ review.viewerName }} bu yazışmayı {{ time(review.accessedAt) }} tarihinde inceledi.</p>
        }
        <ol class="thread">
          @for (message of open.messages; track message.id) {
            <li [class.mine]="message.mine"><span class="mk-muted small">{{ message.mine ? 'Siz' : message.senderName }} · {{ time(message.sentAt) }}</span>
              @if (message.body) { <p>{{ message.body }}</p> }
              @if (message.attachment; as file) {
                <button type="button" class="link file" (click)="download(open.conversation.id, file)" [disabled]="busy()">📎 {{ fileText(file) }}</button>
              }</li>
          }
        </ol>
        @if (receipt(open); as text) { <p class="mk-muted small" style="margin: 0; text-align: right">{{ text }}</p> }
        <label class="field">Yanıt<textarea [(ngModel)]="reply" [maxlength]="max" rows="4"></textarea>
          <span class="mk-muted small">{{ reply.length }} / {{ max }} karakter</span></label>
        <div class="actions"><button type="button" class="ds-btn ds-btn-primary" (click)="send()" [disabled]="busy() || !reply.trim()">Gönder</button>
          @if (filesEnabled) {
            <label class="ds-btn file-pick">Dosya gönder<input type="file" [accept]="accept" (change)="sendFile($event)" [disabled]="busy()"></label>
            <span class="mk-muted small">PDF, JPG veya PNG; en fazla 10 MB.</span>
          }
        </div>
      </section>
    } @else {
      <div class="actions" style="margin-bottom: 12px">
        <button type="button" class="ds-btn ds-btn-primary" (click)="startNew()">Yeni mesaj</button>
      </div>
      <ul class="rows">
        @for (item of conversations; track item.id) {
          <li><button type="button" class="conversation" (click)="open(item)">
            <span><strong>{{ counterpart(item) }}</strong>@if (item.unread) { <span class="badge">Yeni</span> }<br>
              <span class="mk-muted small">{{ item.studentName }} · {{ time(item.lastMessageAt) }}</span></span></button></li>
        } @empty { <li class="mk-muted">Henüz mesaj yok. Kurumunuza ya da çocuğunuzun öğretmenine yazabilirsiniz.</li> }
      </ul>
    }
  `,
  changeDetection: ChangeDetectionStrategy.Eager,
  styles: `
    .box { padding: 16px 18px; border: 1px solid var(--ds-line); border-radius: 14px; background: var(--ds-surface); }
    .stack { display: flex; flex-direction: column; gap: 12px; }
    h2 { margin: 0; font-size: 18px; }
    .field { display: flex; flex-direction: column; gap: 6px; font-weight: 600; }
    .field select, .field textarea { font: inherit; font-weight: 400; padding: 10px 12px; border: 1px solid var(--ds-line); border-radius: 10px;
      background: var(--ds-surface); color: var(--ds-text); }
    .actions { display: flex; gap: 8px; flex-wrap: wrap; }
    .small { font-size: 13px; }
    .rows { list-style: none; margin: 0; padding: 0; }
    .rows > li { border-bottom: 1px solid var(--ds-line); }
    .conversation { width: 100%; min-height: 56px; padding: 12px 4px; text-align: left; background: none; border: 0; font: inherit; color: var(--ds-text); cursor: pointer; }
    .badge { margin-left: 8px; padding: 2px 10px; border-radius: 999px; background: var(--ds-primary); color: var(--ds-on-primary, #fff); font-size: 13px; }
    .link { align-self: flex-start; min-height: 40px; background: none; border: 0; padding: 0; font: inherit; color: var(--ds-primary); cursor: pointer; }
    .thread { list-style: none; margin: 0; padding: 0; display: flex; flex-direction: column; gap: 10px; }
    .thread li { align-self: flex-start; max-width: 85%; padding: 8px 12px; border-radius: 12px; background: var(--mk-soft); color: var(--mk-on-soft); }
    .thread li.mine { align-self: flex-end; background: color-mix(in srgb, var(--ds-primary) 12%, transparent); color: var(--ds-text); }
    .thread p { margin: 4px 0 0; white-space: pre-line; overflow-wrap: anywhere; }
    .file { display: block; margin-top: 6px; text-align: left; overflow-wrap: anywhere; }
    .file-pick { position: relative; overflow: hidden; }
    .file-pick input { position: absolute; inset: 0; opacity: 0; cursor: pointer; }
  `
})
export class GuardianMessagesComponent implements OnInit {
  private readonly api = inject(MaxkampusApi);
  @Input({ required: true }) children: GuardianChild[] = [];
  @Input({ required: true }) conversations: GuardianConversation[] = [];
  /** Files in messages are switched on (and scanned) on the server. */
  @Input() filesEnabled = false;
  /** A conversation was read or written: the panel reloads the list and the unread count. */
  @Output() readonly changed = new EventEmitter<void>();

  readonly max = MESSAGE_MAX;
  readonly counterpart = counterpartText;
  readonly label = targetLabel;
  readonly receipt = guardianReadReceipt;
  readonly time = messageTime;
  readonly fileText = fileLabel;
  readonly accept = FILE_ACCEPT;
  readonly detail = signal<GuardianConversationDetail | null>(null);
  readonly composing = signal(false);
  readonly studentId = signal('');
  readonly targets = signal<GuardianMessageTarget[]>([]);
  readonly targetIndex = signal(0);
  readonly target = computed(() => this.targets()[this.targetIndex()] ?? null);
  readonly busy = signal(false);
  readonly error = signal('');
  body = '';
  reply = '';

  ngOnInit(): void {
    if (this.children.length === 1) void this.pickChild(this.children[0].studentId);
  }

  startNew(): void {
    this.composing.set(true);
    this.error.set('');
    this.body = '';
  }

  close(): void { this.detail.set(null); this.reply = ''; }

  async pickChild(studentId: string): Promise<void> {
    this.studentId.set(studentId);
    this.targets.set([]);
    this.targetIndex.set(0);
    try { this.targets.set(await this.api.guardianMessageTargets(studentId)); }
    catch (error) { this.error.set(messageProblem(error, 'Yazabileceğiniz kişiler yüklenemedi.')); }
  }

  async open(item: GuardianConversation): Promise<void> {
    this.error.set('');
    try {
      this.detail.set(await this.api.guardianConversation(item.id));
      if (item.unread) this.changed.emit();
    } catch (error) { this.error.set(messageProblem(error, 'Mesajlar açılamadı.')); }
  }

  async start(): Promise<void> {
    const target = this.target();
    if (!target) return;
    await this.run(async () => {
      this.detail.set(await this.api.startGuardianConversation({ id: crypto.randomUUID(), messageId: crypto.randomUUID(), studentId: this.studentId(),
        kind: target.kind === 'InstitutionGuardian' ? 2 : 1, teacherUserId: target.teacherUserId, body: this.body }));
      this.composing.set(false);
      this.body = '';
      this.changed.emit();
    });
  }

  async send(): Promise<void> {
    const open = this.detail();
    if (!open) return;
    await this.run(async () => {
      this.detail.set(await this.api.sendGuardianMessage(open.conversation.id, this.reply));
      this.reply = '';
      this.changed.emit();
    });
  }

  async sendFile(event: Event): Promise<void> {
    const input = event.target as HTMLInputElement;
    const file = input.files?.[0];
    input.value = '';
    const open = this.detail();
    if (!file || !open) return;
    const problem = fileCheck(file);
    if (problem) { this.error.set(problem); return; }
    await this.run(async () => {
      this.detail.set(await this.api.sendGuardianFile(open.conversation.id, file));
      this.changed.emit();
    });
  }

  /** Files need the session, so they come as a blob and open from a short-lived address. */
  async download(conversationId: string, file: MessageAttachment): Promise<void> {
    this.error.set('');
    try {
      const blob = await this.api.guardianFile(conversationId, file.id);
      const url = URL.createObjectURL(blob);
      const link = document.createElement('a');
      link.href = url;
      link.download = file.fileName;
      link.click();
      setTimeout(() => URL.revokeObjectURL(url), 60_000);
    } catch (error) { this.error.set(messageProblem(error, 'Dosya açılamadı.')); }
  }

  private async run(action: () => Promise<void>): Promise<void> {
    this.busy.set(true);
    this.error.set('');
    try { await action(); } catch (error) { this.error.set(messageProblem(error, 'Mesaj gönderilemedi.')); } finally { this.busy.set(false); }
  }
}
