import { DatePipe } from '@angular/common';
import { Component, DestroyRef, OnInit, inject, signal, ChangeDetectionStrategy } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormsModule } from '@angular/forms';
import { Observable, catchError, finalize, forkJoin, of } from 'rxjs';
import {
  AI_DATA_CLASS_NAMES, AI_HOSTING_NAMES, AI_ROUTE_NAMES, AiAdminService, AiEvalCase, AiEvalRun, AiMe, AiModel, AiPrompt, AiPromptVariant, AiRoute, AiUse, AiUseModel, AiUseSettings, aiError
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
          <label>Bu işin aylık bulut kotası (TL, boşsa sınırsız)<input name="uquota" type="number" min="0" step="1" [(ngModel)]="settings.monthlyApiBudget"></label>
          <fieldset class="wide"><legend>Modeller (işaretlediğiniz sırayla denenir)</legend>
            @if (!models().length) { <p class="muted">Önce "Sağlayıcılar ve modeller" sayfasından bir model ekleyin.</p> }
            @for (model of models(); track model.id) {
              <label class="check"><input type="checkbox" [name]="'umodel' + model.id" [checked]="settings.models.includes(model.id)" (change)="toggleModel(model.id)">
                {{ order(model.id) }}{{ model.name }} ({{ model.providerName }}, {{ hostingNames[model.hosting] }})@if (!model.isActive) { , kapalı }</label>
            }</fieldset>
          <fieldset><legend>Çıktı</legend>
            <label class="check"><input type="checkbox" name="ujson" [(ngModel)]="settings.jsonOutput"> Yanıt JSON olmalı</label>
            <label class="check"><input type="checkbox" name="uthink" [(ngModel)]="settings.thinkingOff"> Düşünme adımını kapat (daha hızlı)</label>
            <label class="check"><input type="checkbox" name="uactive" [(ngModel)]="settings.isActive"> Açık</label>
            <label class="check"><input type="checkbox" name="ulock" [(ngModel)]="settings.promptLocked"> İstemi kilitle (editörler değiştiremez)</label></fieldset>
          <label class="wide">Yanıtta bulunması gereken alanlar (her satıra bir yol)
            <textarea name="upaths" [(ngModel)]="requiredPaths" aria-describedby="owner-paths"></textarea></label>
          <p id="owner-paths" class="muted wide">Sahibi servisin şart koştuğu alanlar kaldırılamaz: {{ use.ownerPaths.join(', ') || 'yok' }}.</p>
          <div class="actions"><button type="submit" [disabled]="saving()">Ayarları kaydet</button>
            <button type="button" (click)="exportUse(use)">Dışa aktar (JSON)</button></div>
        </form>
      }
      @if (use.promptLocked && !me()?.canManage) { <p class="muted">Bu istemi yönetici kilitledi; taslak ve yayın kapalı.</p> }

      <form class="form" (ngSubmit)="saveDraft(use)" aria-labelledby="prompt-title">
        <h4 id="prompt-title">İstem taslağı</h4>
        <label class="wide">Sistem metni (modelin rolü)<textarea name="psystem" maxlength="20000" [(ngModel)]="draft.systemText"></textarea></label>
        <label class="wide">İstem metni<textarea name="puser" required maxlength="60000" [(ngModel)]="draft.userTemplate" aria-describedby="prompt-help"></textarea></label>
        <p id="prompt-help" class="muted wide">Servisin gönderdiği değerler süslü parantezle yazılır, örneğin {{ '{' }}count{{ '}' }}. Yayındaki sürümde kullanılanlar:
          {{ publishedVariables() || 'yok' }}.</p>
        <fieldset class="wide"><legend>Model varyantları (isteğe bağlı)</legend>
          <p class="muted">Bir model aynı işi farklı bir anlatımla daha iyi yapıyorsa, yalnız o model için ayrı metin yazın. Varyantı olmayan model ana metni alır.</p>
          @for (variant of variants; track $index; let i = $index) {
            <div class="form">
              <label>Model<select [name]="'vmodel' + i" required [(ngModel)]="variant.modelId">
                @for (model of useModels(); track model.id) { <option [value]="model.id">{{ model.name }} ({{ hostingNames[model.hosting] }})</option> }</select></label>
              <label class="wide">Sistem metni<textarea [name]="'vsystem' + i" maxlength="20000" [(ngModel)]="variant.systemText"></textarea></label>
              <label class="wide">İstem metni<textarea [name]="'vuser' + i" required maxlength="60000" [(ngModel)]="variant.userTemplate"></textarea></label>
              <div class="actions"><button type="button" (click)="removeVariant(i)">Bu varyantı kaldır</button></div>
            </div>
          }
          @if (!useModels().length) { <p class="muted">Bu işe henüz model atanmadı; varyant yazmak için yönetici model atamalı.</p> }
          @else { <div class="actions"><button type="button" (click)="addVariant()">Model varyantı ekle</button></div> }
        </fieldset>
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
              <button type="button" [disabled]="saving() || !cases().length" (click)="evaluate(use, prompt)">Ölç</button>
              @if (prompt.status !== 'Published' && (me()?.canPublishPrompts || (prompt.status === 'Draft' && me()?.canPublishMeasured))) {
                <button type="button" [disabled]="saving()" (click)="publish(use, prompt)">{{ prompt.status === 'Draft' ? 'Yayımla' : 'Bu sürüme dön' }}</button>
              }</td></tr>
        }</tbody>
      </table></div>
      @if (!me()?.canPublishPrompts) { <p class="muted">Taslağı, bütün ölçüm örneklerini geçtikten sonra yayımlayabilirsiniz. Eski sürüme yalnız yönetici döner.</p> }

      <h4>Ölçüm örnekleri</h4>
      <p class="muted">Bir istemin doğru çalıştığını gösteren örnekler. "Ölç" düğmesi seçtiğiniz sürümü bu örneklerle dener.</p>
      @if (run(); as r) {
        <div class="tile" [attr.role]="r.allPassed ? 'status' : 'alert'">
          <strong>Sürüm {{ r.promptVersion }}: {{ r.passed }} / {{ r.total }} örnek geçti</strong>
          <span class="muted">{{ r.model }}, {{ r.at | date: 'dd.MM.yyyy HH:mm' }}</span>
          <ul>@for (item of r.cases; track $index) { <li>{{ item.name }}: {{ item.passed ? 'geçti' : 'kaldı (' + item.problems.join('; ') + ')' }}</li> }</ul>
        </div>
      }
      @if (!cases().length) { <p>Henüz örnek yok. Aşağıdan ilk örneği ekleyin.</p> }
      <ul class="cards">@for (item of cases(); track item.id) {
        <li class="card" [class.off]="!item.isActive"><strong>{{ item.name }}</strong>
          <span class="muted">Geçmeli: {{ item.mustContain.join(', ') || 'yok' }}</span>
          <span class="muted">Geçmemeli: {{ item.mustNotContain.join(', ') || 'yok' }}</span>
          <div class="actions"><button type="button" (click)="editCase(item)">Düzenle</button>
            <button type="button" [disabled]="saving()" (click)="deleteCase(use, item)">Sil</button></div></li>
      }</ul>
      <form class="form" (ngSubmit)="saveCase(use)" aria-labelledby="case-title">
        <h4 id="case-title">{{ caseId ? 'Örneği düzenle' : 'Yeni örnek' }}</h4>
        <label>Ad<input name="cname" required maxlength="120" [(ngModel)]="caseForm.name"></label>
        <label class="wide">Değişkenler (her satıra ad=değer)<textarea name="cvars" [(ngModel)]="caseForm.variables"></textarea></label>
        <label>Yanıtta geçmeli (her satıra bir ifade)<textarea name="cmust" [(ngModel)]="caseForm.mustContain"></textarea></label>
        <label>Yanıtta geçmemeli<textarea name="cnot" [(ngModel)]="caseForm.mustNotContain"></textarea></label>
        <div class="actions"><button type="submit" [disabled]="saving()">{{ caseId ? 'Örneği kaydet' : 'Örnek ekle' }}</button>
          @if (caseId) { <button type="button" (click)="resetCase()">Vazgeç</button> }</div>
      </form>
    }
  </section>`,
  changeDetection: ChangeDetectionStrategy.Eager,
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
  readonly useModels = signal<AiUseModel[]>([]);
  variants: AiPromptVariant[] = [];
  readonly cases = signal<AiEvalCase[]>([]);
  readonly run = signal<AiEvalRun | null>(null);
  caseId: string | null = null;
  caseForm = { name: '', variables: '', mustContain: '', mustNotContain: '' };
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
    this.error.set(null); this.notice.set(null); this.prompts.set([]); this.cases.set([]); this.run.set(null); this.resetCase();
    this.ai.evalCases(use.id).pipe(takeUntilDestroyed(this.destroyRef)).subscribe({ next: cases => this.cases.set(cases), error: () => undefined });
    this.useModels.set([]); this.variants = [];
    this.ai.useModels(use.id).pipe(takeUntilDestroyed(this.destroyRef)).subscribe({ next: models => this.useModels.set(models), error: () => undefined });
    this.ai.prompts(use.id).pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: prompts => {
        this.prompts.set(prompts);
        const start = prompts.find(p => p.status === 'Draft') ?? prompts.find(p => p.status === 'Published') ?? prompts[0];
        this.draft = { systemText: start?.systemText ?? '', userTemplate: start?.userTemplate ?? '', note: start?.status === 'Draft' ? start.note ?? '' : '' };
        this.variants = (start?.variants ?? []).map(variant => ({ ...variant }));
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
    this.run_(this.ai.configureUse(use.id, request), 'Ayarlar kaydedilemedi.', saved => { this.replace(saved); return 'Ayarlar kaydedildi.'; });
  }

  saveDraft(use: AiUse) {
    if (!this.draft.userTemplate.trim()) { this.error.set('İstem metnini yazın.'); return; }
    if (this.variants.some(variant => !variant.modelId || !variant.userTemplate.trim())) { this.error.set('Her varyant için modeli seçin ve istem metnini yazın.'); return; }
    this.run_(this.ai.saveDraft(use.id, { systemText: this.draft.systemText, userTemplate: this.draft.userTemplate, note: this.draft.note.trim() || null, variants: this.variants }),
      'Taslak kaydedilemedi.', saved => { this.reloadPrompts(use); return `Taslak kaydedildi (sürüm ${saved.version}).`; });
  }

  publish(use: AiUse, prompt: AiPrompt) {
    this.run_(this.ai.publish(use.id, prompt.version), 'İstem yayımlanamadı.', saved => {
      this.replace({ ...use, publishedPromptVersion: saved.version }); this.reloadPrompts(use); return `Sürüm ${saved.version} yayında.`;
    });
  }

  evaluate(use: AiUse, prompt: AiPrompt) {
    this.run.set(null);
    this.run_(this.ai.evaluate(use.id, prompt.version), 'Ölçüm çalıştırılamadı.', result => {
      this.run.set(result); return result.allPassed ? 'Bütün örnekler geçti.' : 'Bazı örnekler kaldı; ayrıntılar aşağıda.';
    });
  }

  editCase(item: AiEvalCase) {
    this.caseId = item.id;
    this.caseForm = { name: item.name, variables: Object.entries(item.variables).map(([k, v]) => `${k}=${v}`).join('\n'), mustContain: item.mustContain.join('\n'),
      mustNotContain: item.mustNotContain.join('\n') };
  }

  resetCase() { this.caseId = null; this.caseForm = { name: '', variables: '', mustContain: '', mustNotContain: '' }; }

  saveCase(use: AiUse) {
    if (!this.caseForm.name.trim()) { this.error.set('Örneğe bir ad verin.'); return; }
    const variables: Record<string, string> = {};
    for (const line of this.caseForm.variables.split('\n')) {
      const at = line.indexOf('=');
      if (at > 0) variables[line.slice(0, at).trim()] = line.slice(at + 1).trim();
    }
    this.run_(this.ai.saveEvalCase(use.id, this.caseId, { name: this.caseForm.name.trim(), variables, mustContain: this.caseForm.mustContain,
      mustNotContain: this.caseForm.mustNotContain, isActive: true }), 'Örnek kaydedilemedi.', () => { this.resetCase(); this.reloadCases(use); return 'Örnek kaydedildi.'; });
  }

  deleteCase(use: AiUse, item: AiEvalCase) {
    this.run_(this.ai.deleteEvalCase(use.id, item.id), 'Örnek silinemedi.', () => { this.reloadCases(use); return 'Örnek silindi.'; });
  }

  exportUse(use: AiUse) {
    this.ai.exportUse(use.id).pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: file => {
        const link = document.createElement('a');
        link.href = URL.createObjectURL(new Blob([JSON.stringify(file, null, 2)], { type: 'application/json' }));
        link.download = `${use.key}.json`; link.click(); URL.revokeObjectURL(link.href);
      },
      error: e => this.error.set(aiError(e, 'Dışa aktarılamadı.'))
    });
  }

  private reloadCases(use: AiUse) {
    this.ai.evalCases(use.id).pipe(takeUntilDestroyed(this.destroyRef)).subscribe({ next: cases => this.cases.set(cases), error: () => undefined });
  }

  copy(prompt: AiPrompt) {
    this.draft = { systemText: prompt.systemText, userTemplate: prompt.userTemplate, note: `Sürüm ${prompt.version} temel alındı` };
    this.variants = (prompt.variants ?? []).map(variant => ({ ...variant }));
  }

  addVariant() {
    const free = this.useModels().find(model => !this.variants.some(variant => variant.modelId === model.id));
    this.variants = [...this.variants, { modelId: free?.id ?? '', systemText: this.draft.systemText, userTemplate: this.draft.userTemplate }];
  }

  removeVariant(index: number) { this.variants = this.variants.filter((_, i) => i !== index); }

  private run_<T>(call: Observable<T>, fallback: string, done: (value: T) => string) {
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
      isActive: use?.isActive ?? true, monthlyApiBudget: use?.monthlyApiBudget ?? null, promptLocked: use?.promptLocked ?? false };
  }
}
