import { DatePipe } from '@angular/common';
import { Component, DestroyRef, OnInit, inject, signal, ChangeDetectionStrategy } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormsModule } from '@angular/forms';
import { Observable, catchError, finalize, forkJoin, of } from 'rxjs';
import {
  AI_CATEGORY_NAMES, AI_HOSTING_NAMES, AiAccessLogEntry, AiAdminService, AiAlert, AiConversation, AiConversationDetail, AiConversationMessage, AiConversationSettings, AiInstitutionSetting, AiMe,
  AiRetention, aiError
} from '../../core/services/ai-admin.service';

const STOPPING = ['kendine-zarar', 'siddet', 'istismar'];
const ACTION_NAMES: Record<string, string> = {
  'conversation.view': 'Konuşma açıldı', 'conversation.sample': 'Ölçüm örneği yapıldı', 'retention.postpone': 'Silme ertelendi', 'retention.switch': 'Silme ayarı değişti', 'institution.setting': 'Kurum ayarı değişti',
  'platform.setting': 'Platform ayarı değişti'
};

/**
 * ADR-005 A4: "Konuşmalar ve uyarılar". Students' conversations with a model: what moderation flagged, who may read
 * what (the admin as written, an editor with a pseudonym and masked text; every look is logged), and how long they are
 * kept (90 days, a year when flagged; a week's postponement needs a reason; only the admin switches deletion off).
 */
@Component({
  selector: 'app-ai-conversations-page', standalone: true, imports: [FormsModule, DatePipe],
  template: `<section class="ai" aria-labelledby="ai-conv-title">
    <h2 id="ai-conv-title">Konuşmalar ve uyarılar</h2>
    <p>Öğrencilerin yapay zekâyla konuşmaları. Açtığınız her konuşma erişim kaydına yazılır.
      @if (!me()?.canManage) { Öğrenciyi takma adıyla, kişisel bilgileri gizlenmiş olarak görürsünüz. }</p>
    @if (error()) { <p role="alert">{{ error() }}</p> }
    @if (notice()) { <p role="status" class="ok">{{ notice() }}</p> }
    @if (loading()) { <p role="status">Yükleniyor…</p> }

    <h3>İnceleme bekleyen uyarılar ({{ openAlerts().length }})</h3>
    @if (!loading() && !openAlerts().length) { <p>İnceleme bekleyen uyarı yok.</p> }
    <ul class="cards">@for (alert of openAlerts(); track alert.id) {
      <li class="card"><strong>{{ alert.kind === 'Moderation' ? 'İşaretlenen ileti: ' + categories(alert.summary) : 'Haftalık silme özeti' }}</strong>
        @if (alert.kind !== 'Moderation') { <span>{{ alert.summary }}</span> }
        <span class="muted">{{ alert.at | date: 'dd.MM.yyyy HH:mm' }}</span>
        <label>İnceleme notu (isteğe bağlı)<input [name]="'note' + alert.id" maxlength="500" [(ngModel)]="notes[alert.id]"></label>
        <div class="actions">@if (alert.conversationId) { <button type="button" (click)="open(alert.conversationId)">Konuşmayı aç</button> }
          <button type="button" [disabled]="saving()" (click)="review(alert)">İncelendi olarak işaretle</button></div></li>
    }</ul>

    <h3>Saklama ve silme</h3>
    @if (retention(); as r) {
      <ul class="tiles">
        <li class="tile"><span>Konuşma</span><strong>{{ r.conversations }}</strong></li>
        <li class="tile"><span>Bu hafta silinecek</span><strong>{{ r.dueThisWeek }}</strong></li>
        <li class="tile"><span>Silme</span><strong>{{ r.enabled ? 'Açık' : 'Kapalı' }}</strong></li>
      </ul>
      <p class="muted">Konuşmalar son iletiden {{ r.rawDays }} gün sonra, işaretlenenler {{ r.flaggedDays }} gün sonra silinir. Hesabını sildiren öğrencinin konuşmaları
        bu ayarlara bakılmadan hemen silinir.</p>
      <form class="form" (ngSubmit)="postpone(null)" aria-labelledby="postpone-title">
        <h4 id="postpone-title">Silmeyi bir hafta ertele</h4>
        <label class="wide">Gerekçe (zorunlu, kayda geçer)<input name="reason" maxlength="500" [(ngModel)]="reason"></label>
        <div class="actions"><button type="submit" [disabled]="saving() || !r.dueThisWeek">Bu hafta silinecek {{ r.dueThisWeek }} konuşmayı ertele</button>
          @if (selected(); as s) { <button type="button" [disabled]="saving()" (click)="postpone(s.conversation.id)">Yalnız açık konuşmayı ertele</button> }
          @if (me()?.canManage) { <button type="button" [disabled]="saving()" (click)="switchRetention(!r.enabled)">{{ r.enabled ? 'Silmeyi durdur' : 'Silmeyi yeniden aç' }}</button> }</div>
      </form>
    }

    <h3>Konuşmalar</h3>
    <form class="form"><label>Göster<select name="flagged" [(ngModel)]="filter" (ngModelChange)="loadConversations()">
      <option value="">Hepsi</option><option value="true">Yalnız işaretlenenler</option></select></label></form>
    @if (!loading() && !conversations().length) { <p>Henüz konuşma yok.</p> } @else {
      <div class="scroll"><table>
        <thead><tr><th scope="col">Öğrenci</th><th scope="col">İş</th><th scope="col">Son ileti</th><th scope="col">İleti</th><th scope="col">Durum</th>
          <th scope="col">Silinme</th><th scope="col">İşlem</th></tr></thead>
        <tbody>@for (c of conversations(); track c.id) {
          <tr><td>{{ c.subject }}</td><td>{{ c.useKey }}</td><td>{{ c.lastMessageAt | date: 'dd.MM.yyyy HH:mm' }}</td><td class="num">{{ c.messageCount }}</td>
            <td>{{ c.flagged ? 'İşaretlendi' : 'Olağan' }}</td>
            <td>{{ c.deleteAfter | date: 'dd.MM.yyyy' }}@if (c.postponeCount) { <br><span class="muted">{{ c.postponeCount }} kez ertelendi</span> }</td>
            <td><button type="button" (click)="open(c.id)">Aç</button></td></tr>
        }</tbody>
      </table></div>
    }
    @if (selected(); as s) {
      <h4>{{ s.conversation.subject }} ile konuşma</h4>
      <ol class="cards" aria-label="İletiler">@for (m of s.messages; track m.id) {
        <li class="card" [class.selected]="m.role === 'User'"><strong>{{ m.role === 'User' ? 'Öğrenci' : 'Yardımcı' }}</strong>
          <pre>{{ m.text }}</pre>
          <span class="muted">{{ m.at | date: 'dd.MM.yyyy HH:mm' }}@if (m.model) { , {{ m.model }} ({{ m.hosting ? hostingNames[m.hosting] : '' }}@if (m.sentMasked) { , gizlenmiş metinle }) }</span>
          @if (m.categories.length) { <span class="tag">{{ categories(m.categories.join(',')) }}</span> }
          @if (m.role === 'User' && !stopped(m)) {
            <div class="actions"><button type="button" [disabled]="saving()" (click)="keep(s.conversation.id, m)">Ölçüm örneği olarak sakla</button></div>
          }</li>
      }</ol>
      <label>Ölçüm örneğinin adı<input name="sampleName" maxlength="120" [(ngModel)]="sampleName"></label>
      <p class="muted">Örnek, kişisel bilgiler gizlenmiş metinle ve süresiz saklanır; öğrencinin hesabı ve kurumu örneğe yazılmaz. Konu gibi eksik alanları
        Kullanım alanları ve istemler sayfasındaki ölçüm örneklerinden tamamlayın.</p>
    }

    @if (me()?.canManage) {
      <h3>Ayarlar</h3>
      @if (settings(); as st) {
        <form class="form" (ngSubmit)="saveSettings()" aria-labelledby="conv-settings-title">
          <h4 id="conv-settings-title">Uyarılar ve öğrenci metni</h4>
          <label class="wide">Uyarı e-postası alıcıları (her satıra bir adres)<textarea name="emails" [(ngModel)]="form.alertEmails"></textarea></label>
          <label class="wide">İşaretlenen iletide öğrenciye verilen yanıt<textarea name="safe" maxlength="1500" required [(ngModel)]="form.safeReply"></textarea></label>
          <label class="check wide"><input type="checkbox" name="cloud" [(ngModel)]="form.studentTextToCloud" [disabled]="!st.deploymentAllowsCloud">
            Bir kuruma bağlı olmayan öğrencilerin metni, kişisel bilgiler gizlenerek bulut modele gidebilir</label>
          @if (!st.deploymentAllowsCloud) { <p class="muted wide">Öğrenci metni bu kurulumda yalnız kendi sunucumuzda işlenir. Hukuk paketi tamamlanınca kurulum ayarından açılır.</p> }
          <div class="actions"><button type="submit" class="primary" [disabled]="saving()">Ayarları kaydet</button></div>
        </form>
      }
      <form class="form" (ngSubmit)="saveInstitution()" aria-labelledby="inst-title">
        <h4 id="inst-title">Kurum ayarı</h4>
        <label>Kurum kimliği<input name="iid" required [(ngModel)]="institution.id"></label>
        <label>Kurum adı<input name="iname" maxlength="200" [(ngModel)]="institution.name"></label>
        <label class="check"><input type="checkbox" name="icloud" [(ngModel)]="institution.studentTextToCloud"> Öğrenci metni gizlenerek bulut modele gidebilir</label>
        <label class="wide">Gerekçe (zorunlu, kayda geçer)<input name="ireason" maxlength="500" [(ngModel)]="institution.reason"></label>
        <div class="actions"><button type="submit" [disabled]="saving()">Kurum ayarını kaydet</button></div>
      </form>
      @if (institutions().length) {
        <div class="scroll"><table><thead><tr><th scope="col">Kurum</th><th scope="col">Öğrenci metni</th><th scope="col">Değişti</th></tr></thead>
          <tbody>@for (i of institutions(); track i.institutionId) {
            <tr><td>{{ i.name || i.institutionId }}</td><td>{{ i.studentTextToCloud ? 'Bulut açık (gizlenerek)' : 'Yalnız kendi sunucumuz' }}</td><td>{{ i.updatedAt | date: 'dd.MM.yyyy HH:mm' }}</td></tr>
          }</tbody></table></div>
      }

      <h3>Erişim kaydı</h3>
      @if (!log().length) { <p>Henüz kayıt yok.</p> } @else {
        <div class="scroll"><table><thead><tr><th scope="col">Zaman</th><th scope="col">Kim</th><th scope="col">Ne</th><th scope="col">Hedef</th><th scope="col">Gerekçe</th></tr></thead>
          <tbody>@for (entry of log(); track $index) {
            <tr><td>{{ entry.at | date: 'dd.MM.yyyy HH:mm' }}</td><td>{{ entry.role === 'admin' ? 'Yönetici' : 'Editör' }}<br><span class="muted">{{ entry.userId }}</span></td>
              <td>{{ actionNames[entry.action] || entry.action }}</td><td>{{ entry.target }}</td><td>{{ entry.reason }}</td></tr>
          }</tbody></table></div>
      }
    }
  </section>`,
  changeDetection: ChangeDetectionStrategy.Eager,
  styleUrl: './ai.scss'
})
export class AiConversationsPage implements OnInit {
  private readonly ai = inject(AiAdminService);
  private readonly destroyRef = inject(DestroyRef);
  readonly hostingNames = AI_HOSTING_NAMES; readonly actionNames = ACTION_NAMES;
  readonly me = signal<AiMe | null>(null);
  readonly openAlerts = signal<AiAlert[]>([]);
  readonly conversations = signal<AiConversation[]>([]);
  readonly selected = signal<AiConversationDetail | null>(null);
  readonly retention = signal<AiRetention | null>(null);
  readonly settings = signal<AiConversationSettings | null>(null);
  readonly institutions = signal<AiInstitutionSetting[]>([]);
  readonly log = signal<AiAccessLogEntry[]>([]);
  readonly loading = signal(false);
  readonly saving = signal(false);
  readonly error = signal<string | null>(null);
  readonly notice = signal<string | null>(null);
  notes: Record<string, string> = {};
  filter = ''; reason = ''; sampleName = '';
  form = { studentTextToCloud: false, alertEmails: '', safeReply: '' };
  institution = { id: '', name: '', studentTextToCloud: false, reason: '' };

  ngOnInit() {
    this.loading.set(true);
    this.ai.me().pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: me => { this.me.set(me); this.load(); },
      error: e => { this.loading.set(false); this.error.set(aiError(e, 'Yapay zekâ servisine ulaşılamadı. Yeniden deneyin.')); }
    });
  }

  load() {
    this.loading.set(true);
    forkJoin({ alerts: this.ai.alerts(true), conversations: this.ai.conversations(this.filter === 'true' ? true : null), retention: this.ai.retention() })
      .pipe(takeUntilDestroyed(this.destroyRef), finalize(() => this.loading.set(false))).subscribe({
        next: r => { this.openAlerts.set(r.alerts); this.conversations.set(r.conversations); this.retention.set(r.retention); },
        error: e => this.error.set(aiError(e, 'Konuşmalar yüklenemedi. Yeniden deneyin.'))
      });
    if (this.me()?.canManage) this.loadAdmin();
  }

  private loadAdmin() {
    forkJoin({ settings: this.ai.conversationSettings(), institutions: this.ai.institutions(), log: this.ai.accessLog() })
      .pipe(takeUntilDestroyed(this.destroyRef), catchError(() => of(null))).subscribe(r => {
        if (!r) return;
        this.settings.set(r.settings); this.institutions.set(r.institutions); this.log.set(r.log);
        this.form = { studentTextToCloud: r.settings.studentTextToCloud, alertEmails: r.settings.alertEmails.join('\n'), safeReply: r.settings.safeReply };
      });
  }

  loadConversations() {
    this.ai.conversations(this.filter === 'true' ? true : null).pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: list => this.conversations.set(list), error: e => this.error.set(aiError(e, 'Konuşmalar yüklenemedi.'))
    });
  }

  open(id: string) {
    this.error.set(null);
    this.ai.conversation(id).pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: detail => this.selected.set(detail), error: e => this.error.set(aiError(e, 'Konuşma açılamadı.'))
    });
  }

  review(alert: AiAlert) {
    this.run(this.ai.reviewAlert(alert.id, this.notes[alert.id]?.trim() || null), 'Uyarı işaretlenemedi.', () => {
      this.openAlerts.update(list => list.filter(item => item.id !== alert.id)); return 'Uyarı incelendi olarak işaretlendi.';
    });
  }

  postpone(conversationId: string | null) {
    if (this.reason.trim().length < 10) { this.error.set('Erteleme için gerekçe yazın (en az 10 karakter).'); return; }
    this.run(this.ai.postpone(conversationId ? [conversationId] : null, this.reason.trim()), 'Silme ertelenemedi.', r => {
      this.reason = ''; this.load(); if (conversationId) this.open(conversationId);
      return `${r.postponed} konuşmanın silinmesi bir hafta ertelendi.`;
    });
  }

  switchRetention(enabled: boolean) {
    if (this.reason.trim().length < 10) { this.error.set('Silme ayarını değiştirmek için gerekçe yazın (en az 10 karakter).'); return; }
    this.run(this.ai.switchRetention(enabled, this.reason.trim()), 'Silme ayarı değiştirilemedi.', r => {
      this.retention.set(r); this.reason = ''; this.loadAdmin(); return enabled ? 'Silme yeniden açıldı.' : 'Silme durduruldu.';
    });
  }

  saveSettings() {
    this.run(this.ai.saveConversationSettings(this.form), 'Ayarlar kaydedilemedi.', saved => { this.settings.set(saved); this.loadAdmin(); return 'Ayarlar kaydedildi.'; });
  }

  saveInstitution() {
    if (!this.institution.id.trim() || this.institution.reason.trim().length < 10) { this.error.set('Kurum kimliğini ve gerekçeyi (en az 10 karakter) yazın.'); return; }
    this.run(this.ai.setInstitution(this.institution.id.trim(), { name: this.institution.name.trim(), studentTextToCloud: this.institution.studentTextToCloud,
      reason: this.institution.reason.trim() }), 'Kurum ayarı kaydedilemedi.', () => {
      this.institution = { id: '', name: '', studentTextToCloud: false, reason: '' }; this.loadAdmin(); return 'Kurum ayarı kaydedildi.';
    });
  }

  stopped(message: AiConversationMessage) { return message.categories.some(category => STOPPING.includes(category)); }

  keep(conversationId: string, message: AiConversationMessage) {
    if (!this.sampleName.trim()) { this.error.set('Ölçüm örneğine bir ad verin.'); return; }
    this.run(this.ai.keepAsExample(conversationId, message.id, this.sampleName.trim()), 'Örnek saklanamadı.', saved => { this.sampleName = ''; return `"${saved.name}" ölçüm örneklerine eklendi.`; });
  }

  categories(list: string) { return list.split(',').map(item => AI_CATEGORY_NAMES[item.trim()] ?? item.trim()).join(', '); }

  private run<T>(call: Observable<T>, fallback: string, done: (value: T) => string) {
    this.saving.set(true); this.error.set(null); this.notice.set(null);
    call.pipe(takeUntilDestroyed(this.destroyRef), finalize(() => this.saving.set(false))).subscribe({
      next: value => this.notice.set(done(value)), error: e => this.error.set(aiError(e, fallback))
    });
  }
}
