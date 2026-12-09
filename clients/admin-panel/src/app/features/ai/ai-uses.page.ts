import { DatePipe } from '@angular/common';
import { Component, DestroyRef, OnInit, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormsModule } from '@angular/forms';
import { Observable, catchError, finalize, forkJoin, of } from 'rxjs';
import {
  AI_DATA_CLASS_NAMES, AI_HOSTING_NAMES, AI_ROUTE_NAMES, AiAdminService, AiMe, AiModel, AiPrompt, AiRoute, AiUse, AiUseSettings, aiError
} from '../../core/services/ai-admin.service';

const STATUS_NAMES: Record<string, string> = { Draft: 'Taslak', Published: 'Yayında', Retired: 'Eski sürüm' };

/**
 * ADR-005: "Kullanım alanları ve istemler". A use is one job a service asks for (for example question drafts). Its prompt
 * is written here, never in code; every change is a new version and the published one can be brought back. The system
 * admin also chooses where the job runs (our GPU, a cloud API, or automatically) and with which models.
 */
@Component({
  selector: 'app-ai-uses-page', standalone: true, imports: [FormsModule, DatePipe],
  template: `<section class="ai" aria-labelledby="ai-uses-title">
    <h2 id="ai-uses-title">Kullanım alanları ve istemler</h2>
    <p>Kullanım alanı, bir servisin yapay zekâdan istediği iştir. İstem metni burada yazılır; her değişiklik yeni bir sürümdür ve eski sürüme dönülebilir.</p>
    @if (error()) { <p role="alert">{{ error() }}</p> }
    @if (notice()) { <p role="status" class="ok">{{ notice() }}</p> }
    @if (loading()) { <p role="status">Yükleniyor…</p> }
    @if (!loading() && !error() && !uses().length) { <p>Henüz kullanım alanı yok. Servisler kendi alanlarını kurulumda kaydeder.</p> }

    <ul class="cards">@for (use of uses(); track use.id) {
      <li class="card" [class.off]="!use.isActive" [class.selected]="selected()?.id === use.id">
        <div><strong>{{ use.name }}</strong> @if (!use.isActive) { <span class="tag muted">Kapalı</span> }</div>
        <div class="muted">{{ use.key }}, sahibi {{ use.ownerService }}</div>
        <div class="muted">{{ dataClassNames[use.dataClass] }}, {{ routeNames[use.defaultRoute] }}</div>
        <div>{{ use.publishedPromptVersion ? 'Yayındaki istem: sürüm ' + use.publishedPromptVersion : 'Yayında istem yok; bu iş şu an çalışmaz' }}</div>
        <button type="button" [attr.aria-pressed]="selected()?.id === use.id" (click)="open(use)">Aç</button>
      </li>
    }</ul>

    @if (selected(); as use) {
      <h3>{{ use.name }}</h3>
      @if (me()?.canManage) {
        <form class="form" (ngSubmit)="saveSettings(use)" aria-labelledby="use-settings-title">
          <h4 id="use-settings-title">Nerede ve nasıl çalışır</h4>
          <label>Ad<input name="uname" required maxlength="150" [(ngModel)]="settings.name"></label>
          <label>Nerede çalışsın<select name="uroute" [(ngModel)]="settings.defaultRoute">
            @for (route of routes; track route) { <option [value]="route">{{ routeNames[route] }}</option> }</select></label>
          <label>En çok çıktı jetonu<input name="umax" type="number" min="1" max="200000" required [(ngModel)]="settings.maxOutputTokens"></label>
          <label>Sıcaklık (0 tutarlı, 1 yaratıcı)<input name="utemp" type="number" min="0" max="2" step="0.1" required [(ngModel)]="settings.temperature"></label>
          <fieldset class="wide"><legend>Modeller (işaretlediğiniz sırayla denenir)</legend>
            @if (!models().length) { <p class="muted">Önce "Sağlayıcılar ve modeller" sayfasından bir model ekleyin.</p> }
            @for (model of models(); track model.id) {
              <label class="check"><input type="checkbox" [name]="'umodel' + model.id" [checked]="settings.models.includes(model.id)" (change)="toggleModel(model.id)">
                {{ order(model.id) }}{{ model.name }} ({{ model.providerName }}, {{ hostingNames[model.hosting] }})@if (!model.isActive) { , kapalı }</label>
            }</fieldset>
          <fieldset><legend>Çıktı</legend>
            <label class="check"><input type="checkbox" name="ujson" [(ngModel)]="settings.jsonOutput"> Yanıt JSON olmalı</label>
            <label class="check"><input type="checkbox" name="uthink" [(ngModel)]="settings.thinkingOff"> Düşünme adımını kapat (daha hızlı)</label>
            <label class="check"><input type="checkbox" name="uactive" [(ngModel)]="settings.isActive"> Açık</label></fieldset>
          <label class="wide">Yanıtta bulunması gereken alanlar (her satıra bir yol)
            <textarea name="upaths" [(ngModel)]="requiredPaths" aria-describedby="owner-paths"></textarea></label>
          <p id="owner-paths" class="muted wide">Sahibi servisin şart koştuğu alanlar kaldırılamaz: {{ use.ownerPaths.join(', ') || 'yok' }}.</p>
          <div class="actions"><button type="submit" [disabled]="saving()">Ayarları kaydet</button></div>
        </form>
      }

      <form class="form" (ngSubmit)="saveDraft(use)" aria-labelledby="prompt-title">
        <h4 id="prompt-title">İstem taslağı</h4>
        <label class="wide">Sistem metni (modelin rolü)<textarea name="psystem" maxlength="20000" [(ngModel)]="draft.systemText"></textarea></label>
        <label class="wide">İstem metni<textarea name="puser" required maxlength="60000" [(ngModel)]="draft.userTemplate" aria-describedby="prompt-help"></textarea></label>
        <p id="prompt-help" class="muted wide">Servisin gönderdiği değerler süslü parantezle yazılır, örneğin {{ '{' }}count{{ '}' }}. Yayındaki sürümde kullanılanlar:
          {{ publishedVariables() || 'yok' }}.</p>
        <label class="wide">Değişiklik notu<input name="pnote" maxlength="500" [(ngModel)]="draft.note"></label>
        <div class="actions"><button type="submit" class="primary" [disabled]="saving()">Taslağı kaydet</button></div>
      </form>

      <h4>Sürümler</h4>
      @if (!prompts().length) { <p>Bu alanın henüz istemi yok. Yukarıdan ilk taslağı yazın.</p> }
      <div class="scroll"><table>
        <thead><tr><th scope="col">Sürüm</th><th scope="col">Durum</th><th scope="col">Tarih</th><th scope="col">Not</th><th scope="col">İşlem</th></tr></thead>
        <tbody>@for (prompt of prompts(); track prompt.id) {
          <tr><td class="num">{{ prompt.version }}</td><td>{{ statusNames[prompt.status] }}</td>
            <td>{{ (prompt.publishedAt ?? prompt.createdAt) | date: 'dd.MM.yyyy HH:mm' }}</td><td>{{ prompt.note }}</td>
            <td><button type="button" (click)="copy(prompt)">Taslağa kopyala</button>
              @if (me()?.canPublishPrompts && prompt.status !== 'Published') {
                <button type="button" [disabled]="saving()" (click)="publish(use, prompt)">{{ prompt.status === 'Draft' ? 'Yayımla' : 'Bu sürüme dön' }}</button>
              }</td></tr>
        }</tbody>
      </table></div>
      @if (!me()?.canPublishPrompts) { <p class="muted">Taslağı yönetici yayımlar. Ölçüm setleri eklendiğinde, ölçümü geçen taslağı siz de yayımlayabileceksiniz.</p> }
    }
  </section>`,
  styleUrl: './ai.scss'
})
export class AiUsesPage implements OnInit {
  private readonly ai = inject(AiAdminService);
  private readonly destroyRef = inject(DestroyRef);
  readonly routes: AiRoute[] = ['Auto', 'Local', 'Api'];
  readonly routeNames = AI_ROUTE_NAMES; readonly hostingNames = AI_HOSTING_NAMES; readonly dataClassNames = AI_DATA_CLASS_NAMES; readonly statusNames = STATUS_NAMES;
  readonly me = signal<AiMe | null>(null);
  readonly uses = signal<AiUse[]>([]);
  readonly models = signal<AiModel[]>([]);
  readonly selected = signal<AiUse | null>(null);
  readonly prompts = signal<AiPrompt[]>([]);
  readonly loading = signal(false);
  readonly saving = signal(false);
  readonly error = signal<string | null>(null);
  readonly notice = signal<string | null>(null);
  settings: AiUseSettings = this.settingsOf(null);
  requiredPaths = '';
  draft = { systemText: '', userTemplate: '', note: '' };

  ngOnInit() {
    this.loading.set(true);
    this.ai.me().pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: me => {
        this.me.set(me);
        // Only the system admin may read the model list; an editor works on prompts without it.
        forkJoin({ uses: this.ai.uses(), models: me.canManage ? this.ai.models().pipe(catchError(() => of([] as AiModel[]))) : of([] as AiModel[]) })
          .pipe(takeUntilDestroyed(this.destroyRef), finalize(() => this.loading.set(false))).subscribe({
            next: r => { this.uses.set(r.uses); this.models.set(r.models); },
            error: e => this.error.set(aiError(e, 'Kullanım alanları yüklenemedi. Yeniden deneyin.'))
          });
      },
      error: e => { this.loading.set(false); this.error.set(aiError(e, 'Yapay zekâ servisine ulaşılamadı. Yeniden deneyin.')); }
    });
  }

  open(use: AiUse) {
    this.selected.set(use); this.settings = this.settingsOf(use); this.requiredPaths = use.requiredPaths.join('\n');
    this.error.set(null); this.notice.set(null); this.prompts.set([]);
    this.ai.prompts(use.id).pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: prompts => {
        this.prompts.set(prompts);
        const start = prompts.find(p => p.status === 'Draft') ?? prompts.find(p => p.status === 'Published') ?? prompts[0];
        this.draft = { systemText: start?.systemText ?? '', userTemplate: start?.userTemplate ?? '', note: start?.status === 'Draft' ? start.note ?? '' : '' };
      },
      error: e => this.error.set(aiError(e, 'İstem sürümleri yüklenemedi.'))
    });
  }

  toggleModel(id: string) {
    this.settings.models = this.settings.models.includes(id) ? this.settings.models.filter(m => m !== id) : [...this.settings.models, id];
  }

  order(id: string) { const index = this.settings.models.indexOf(id); return index < 0 ? '' : `${index + 1}. `; }

  publishedVariables() { return this.prompts().find(p => p.status === 'Published')?.variables.map(v => `{${v}}`).join(', ') ?? ''; }

  saveSettings(use: AiUse) {
    const request: AiUseSettings = { ...this.settings, name: this.settings.name.trim(), requiredPaths: this.requiredPaths.split('\n').map(p => p.trim()).filter(Boolean) };
    this.run(this.ai.configureUse(use.id, request), 'Ayarlar kaydedilemedi.', saved => { this.replace(saved); return 'Ayarlar kaydedildi.'; });
  }

  saveDraft(use: AiUse) {
    if (!this.draft.userTemplate.trim()) { this.error.set('İstem metnini yazın.'); return; }
    this.run(this.ai.saveDraft(use.id, { systemText: this.draft.systemText, userTemplate: this.draft.userTemplate, note: this.draft.note.trim() || null }),
      'Taslak kaydedilemedi.', saved => { this.reloadPrompts(use); return `Taslak kaydedildi (sürüm ${saved.version}).`; });
  }

  publish(use: AiUse, prompt: AiPrompt) {
    this.run(this.ai.publish(use.id, prompt.version), 'İstem yayımlanamadı.', saved => {
      this.replace({ ...use, publishedPromptVersion: saved.version }); this.reloadPrompts(use); return `Sürüm ${saved.version} yayında.`;
    });
  }

  copy(prompt: AiPrompt) { this.draft = { systemText: prompt.systemText, userTemplate: prompt.userTemplate, note: `Sürüm ${prompt.version} temel alındı` }; }

  private run<T>(call: Observable<T>, fallback: string, done: (value: T) => string) {
    this.saving.set(true); this.error.set(null); this.notice.set(null);
    call.pipe(takeUntilDestroyed(this.destroyRef), finalize(() => this.saving.set(false))).subscribe({
      next: value => this.notice.set(done(value)), error: e => this.error.set(aiError(e, fallback))
    });
  }

  private reloadPrompts(use: AiUse) {
    this.ai.prompts(use.id).pipe(takeUntilDestroyed(this.destroyRef)).subscribe({ next: prompts => this.prompts.set(prompts), error: () => undefined });
  }

  private replace(use: AiUse) {
    this.uses.update(all => all.map(item => item.id === use.id ? use : item));
    if (this.selected()?.id === use.id) this.selected.set(use);
  }

  private settingsOf(use: AiUse | null): AiUseSettings {
    return { name: use?.name ?? '', defaultRoute: use?.defaultRoute ?? 'Auto', models: [...(use?.models ?? [])], maxOutputTokens: use?.maxOutputTokens ?? 4000,
      temperature: use?.temperature ?? 0.4, thinkingOff: use?.thinkingOff ?? false, jsonOutput: use?.jsonOutput ?? false, requiredPaths: [...(use?.requiredPaths ?? [])],
      isActive: use?.isActive ?? true };
  }
}
