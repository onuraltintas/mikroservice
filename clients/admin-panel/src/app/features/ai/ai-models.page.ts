import { DecimalPipe } from '@angular/common';
import { Component, DestroyRef, OnInit, inject, signal, ChangeDetectionStrategy } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormsModule } from '@angular/forms';
import { catchError, finalize, forkJoin, of } from 'rxjs';
import {
  AI_DATA_CLASS_NAMES, AI_HOSTING_NAMES, AI_KIND_NAMES, AiAdminService, AiDataClass, AiModel, AiModelRequest, AiModelTest, AiProvider, AiProviderKind, AiWorker,
  AiProviderRequest, aiError
} from '../../core/services/ai-admin.service';

const DEFAULT_ADDRESS: Record<AiProviderKind, string> = {
  OpenAiCompatible: 'http://10.8.0.2:8000/v1', OpenAi: 'https://api.openai.com/v1', Gemini: 'https://generativelanguage.googleapis.com/v1beta/openai',
  Anthropic: 'https://api.anthropic.com/v1'
};

/**
 * ADR-005: "Sağlayıcılar ve modeller". A provider is where models run (our own GPU server or a cloud API) with its address
 * and key; a model is one model there with what it can do, what it costs and which data it may see. The key is write-only.
 */
@Component({
  selector: 'app-ai-models-page', standalone: true, imports: [FormsModule, DecimalPipe],
  template: `<section class="ai" aria-labelledby="ai-models-title">
    <h2 id="ai-models-title">Sağlayıcılar ve modeller</h2>
    <p>Sağlayıcı, modellerin çalıştığı yerdir: kendi GPU sunucumuz ya da bir bulut API. Anahtarlar şifreli saklanır ve bir daha gösterilmez.</p>
    @if (error()) { <p role="alert">{{ error() }}</p> }
    @if (notice()) { <p role="status" class="ok">{{ notice() }}</p> }
    @if (loading()) { <p role="status">Yükleniyor…</p> }

    <h3>Sağlayıcılar</h3>
    @if (!loading() && !providers().length) { <p>Henüz sağlayıcı yok. Aşağıdan ilkini ekleyin; ardından modelini tanımlayın.</p> }
    <ul class="cards">@for (provider of providers(); track provider.id) {
      <li class="card" [class.off]="!provider.isActive">
        <div><strong>{{ provider.name }}</strong> <span class="tag">{{ hostingNames[provider.hosting] }}</span>
          @if (!provider.isActive) { <span class="tag muted">Kapalı</span> }</div>
        <div class="muted">{{ kindNames[provider.kind] }}, {{ provider.baseUrl }}</div>
        <div class="muted">{{ provider.hasApiKey ? 'Anahtar kayıtlı' : 'Anahtar yok' }}</div>
        <button type="button" (click)="editProvider(provider)">Düzenle</button>
      </li>
    }</ul>
    <form class="form" (ngSubmit)="saveProvider()" aria-labelledby="provider-form-title">
      <h4 id="provider-form-title">{{ providerId ? 'Sağlayıcıyı düzenle' : 'Yeni sağlayıcı' }}</h4>
      <label>Ad<input name="pname" required maxlength="100" [(ngModel)]="provider.name"></label>
      <label>Tür<select name="pkind" [(ngModel)]="provider.kind" (ngModelChange)="kindChanged($event)" [disabled]="!!providerId">
        @for (kind of kinds; track kind) { <option [value]="kind">{{ kindNames[kind] }}</option> }</select></label>
      <label>Adres<input name="purl" required maxlength="300" [(ngModel)]="provider.baseUrl"></label>
      <label>API anahtarı<input name="pkey" type="password" autocomplete="off" maxlength="500" [(ngModel)]="provider.apiKey"
        [placeholder]="providerId ? 'Değiştirmek için yazın; boş bırakırsanız aynı kalır' : 'Yerel sunucuda boş bırakılabilir'"></label>
      @if (providerId) { <label class="check"><input type="checkbox" name="premove" [(ngModel)]="provider.removeApiKey"> Kayıtlı anahtarı sil</label> }
      <label class="check"><input type="checkbox" name="pactive" [(ngModel)]="provider.isActive"> Açık</label>
      <div class="actions"><button type="submit" class="primary" [disabled]="saving()">{{ providerId ? 'Sağlayıcıyı kaydet' : 'Sağlayıcı ekle' }}</button>
        @if (providerId) { <button type="button" (click)="resetProvider()">Vazgeç</button> }</div>
    </form>

    <h3>Modeller</h3>
    @if (!loading() && providers().length && !models().length) { <p>Henüz model yok. Bir sağlayıcı seçip model kimliğini yazın.</p> }
    <div class="scroll"><table>
      <thead><tr><th scope="col">Model</th><th scope="col">Sağlayıcı</th><th scope="col">Görebileceği veri</th>
        <th scope="col">Fiyat (TL / 1 milyon jeton)</th><th scope="col">Durum</th><th scope="col">İşlem</th></tr></thead>
      <tbody>@for (model of models(); track model.id) {
        <tr [class.off]="!model.isActive"><td><strong>{{ model.name }}</strong><br><span class="muted">{{ model.modelId }}</span></td>
          <td>{{ model.providerName }}<br><span class="muted">{{ hostingNames[model.hosting] }}</span></td>
          <td>{{ classes(model.allowedDataClasses) }}</td>
          <td class="num">girdi {{ model.inputPricePerMillion | number: '1.0-2' }}, çıktı {{ model.outputPricePerMillion | number: '1.0-2' }}</td>
          <td>{{ model.isActive ? 'Açık' : 'Kapalı' }}</td>
          <td><button type="button" (click)="editModel(model)">Düzenle</button>
            <button type="button" [disabled]="testing() === model.id" (click)="test(model)">{{ testing() === model.id ? 'Deneniyor…' : 'Dene' }}</button>
            @if (tests()[model.id]; as result) {
              <p [class.ok]="result.ok" [attr.role]="result.ok ? 'status' : 'alert'">
                {{ result.ok ? 'Yanıt verdi (' + result.durationMs + ' ms): ' + result.text : 'Yanıt vermedi: ' + result.error }}</p>
            }</td></tr>
      }</tbody>
    </table></div>
    @if (providers().length) {
      <form class="form" (ngSubmit)="saveModel()" aria-labelledby="model-form-title">
        <h4 id="model-form-title">{{ modelId ? 'Modeli düzenle' : 'Yeni model' }}</h4>
        <label>Sağlayıcı<select name="mprovider" required [(ngModel)]="model.providerId" [disabled]="!!modelId">
          @for (provider of providers(); track provider.id) { <option [value]="provider.id">{{ provider.name }}</option> }</select></label>
        <label>Görünen ad<input name="mname" required maxlength="100" [(ngModel)]="model.name"></label>
        <label>Model kimliği (sağlayıcıdaki adı)<input name="mid" required maxlength="200" [(ngModel)]="model.modelId"></label>
        <label>JSON çıktısı<select name="mjson" [(ngModel)]="model.json">
          <option value="Full">Şemaya uyar</option><option value="Limited">JSON verir, şema garantisi yok</option><option value="None">Desteklemez</option></select></label>
        <label>En çok çıktı jetonu<input name="mmax" type="number" min="1" max="200000" required [(ngModel)]="model.maxOutputTokens"></label>
        <label>Girdi fiyatı (TL / 1 milyon jeton)<input name="min" type="number" min="0" step="0.01" required [(ngModel)]="model.inputPricePerMillion"></label>
        <label>Çıktı fiyatı (TL / 1 milyon jeton)<input name="mout" type="number" min="0" step="0.01" required [(ngModel)]="model.outputPricePerMillion"></label>
        <label>Önbellekten girdi fiyatı<input name="mcache" type="number" min="0" step="0.01" required [(ngModel)]="model.cachedInputPricePerMillion"></label>
        <fieldset><legend>Görebileceği veri</legend>
          @for (dataClass of dataClasses; track dataClass) {
            <label class="check"><input type="checkbox" [name]="'mclass' + dataClass" [checked]="model.allowedDataClasses.includes(dataClass)"
              (change)="toggleClass(dataClass)"> {{ dataClassNames[dataClass] }}</label>
          }</fieldset>
        <fieldset><legend>Yetenekler</legend>
          <label class="check"><input type="checkbox" name="mthink" [(ngModel)]="model.canDisableThinking"> Düşünme adımı kapatılabilir</label>
          <label class="check"><input type="checkbox" name="mpc" [(ngModel)]="model.promptCache"> İstem önbelleği var</label>
          <label class="check"><input type="checkbox" name="mvision" [(ngModel)]="model.vision"> Görsel okuyabilir</label>
          <label class="check"><input type="checkbox" name="mactive" [(ngModel)]="model.isActive"> Açık</label></fieldset>
        <div class="actions"><button type="submit" class="primary" [disabled]="saving()">{{ modelId ? 'Modeli kaydet' : 'Model ekle' }}</button>
          @if (modelId) { <button type="button" (click)="resetModel()">Vazgeç</button> }</div>
      </form>
    }

    <h3>Yardımcı servisler</h3>
    <p class="muted">Kendi sunucumuzda modellerin yanında çalışır: kaynak araması, belge dönüştürme ve seslendirme.</p>
    <ul class="cards">@for (worker of workers(); track worker.name) {
      <li class="card" [class.off]="!worker.ready"><strong>{{ worker.name }}</strong>
        <span>{{ worker.ready ? 'Hazır' : worker.configured ? 'Yanıt vermiyor' : 'Kapalı' }}</span>
        @if (worker.detail) { <span class="muted">{{ worker.detail }}</span> }</li>
    }</ul>
  </section>`,
  changeDetection: ChangeDetectionStrategy.Eager,
  styleUrl: './ai.scss'
})
export class AiModelsPage implements OnInit {
  private readonly ai = inject(AiAdminService);
  private readonly destroyRef = inject(DestroyRef);
  readonly kinds: AiProviderKind[] = ['OpenAiCompatible', 'Anthropic', 'OpenAi', 'Gemini'];
  readonly dataClasses: AiDataClass[] = ['D0', 'D1', 'D2'];
  readonly kindNames = AI_KIND_NAMES; readonly hostingNames = AI_HOSTING_NAMES; readonly dataClassNames = AI_DATA_CLASS_NAMES;
  readonly providers = signal<AiProvider[]>([]);
  readonly models = signal<AiModel[]>([]);
  readonly workers = signal<AiWorker[]>([]);
  readonly tests = signal<Record<string, AiModelTest>>({});
  readonly testing = signal<string | null>(null);
  readonly loading = signal(false);
  readonly saving = signal(false);
  readonly error = signal<string | null>(null);
  readonly notice = signal<string | null>(null);
  providerId: string | null = null; provider: AiProviderRequest = this.emptyProvider();
  modelId: string | null = null; model: AiModelRequest = this.emptyModel();

  ngOnInit() { this.load(); }

  load() {
    this.loading.set(true); this.error.set(null);
    this.ai.workers().pipe(takeUntilDestroyed(this.destroyRef), catchError(() => of([] as AiWorker[]))).subscribe(workers => this.workers.set(workers));
    forkJoin({ providers: this.ai.providers(), models: this.ai.models() }).pipe(takeUntilDestroyed(this.destroyRef), finalize(() => this.loading.set(false))).subscribe({
      next: r => { this.providers.set(r.providers); this.models.set(r.models); if (!this.model.providerId && r.providers.length) this.model.providerId = r.providers[0].id; },
      error: e => this.error.set(aiError(e, 'Sağlayıcılar yüklenemedi. Yeniden deneyin.'))
    });
  }

  kindChanged(kind: AiProviderKind) { if (!this.providerId) this.provider.baseUrl = DEFAULT_ADDRESS[kind]; }

  editProvider(provider: AiProvider) {
    this.providerId = provider.id;
    this.provider = { name: provider.name, kind: provider.kind, baseUrl: provider.baseUrl, apiKey: '', removeApiKey: false, isActive: provider.isActive };
  }

  resetProvider() { this.providerId = null; this.provider = this.emptyProvider(); }

  saveProvider() {
    if (!this.provider.name.trim() || !this.provider.baseUrl.trim()) { this.error.set('Sağlayıcının adını ve adresini yazın.'); return; }
    const request = { ...this.provider, name: this.provider.name.trim(), baseUrl: this.provider.baseUrl.trim(), apiKey: this.provider.apiKey?.trim() || null };
    this.saving.set(true); this.error.set(null); this.notice.set(null);
    this.ai.saveProvider(this.providerId, request).pipe(takeUntilDestroyed(this.destroyRef), finalize(() => this.saving.set(false))).subscribe({
      next: saved => { this.notice.set(`${saved.name} kaydedildi.`); this.resetProvider(); this.load(); },
      error: e => this.error.set(aiError(e, 'Sağlayıcı kaydedilemedi.'))
    });
  }

  editModel(model: AiModel) {
    this.modelId = model.id;
    const { id: _id, providerName: _providerName, hosting: _hosting, ...rest } = model;
    this.model = { ...rest, allowedDataClasses: [...model.allowedDataClasses] };
  }

  resetModel() { this.modelId = null; this.model = this.emptyModel(); this.model.providerId = this.providers()[0]?.id ?? ''; }

  toggleClass(dataClass: AiDataClass) {
    const current = this.model.allowedDataClasses;
    this.model.allowedDataClasses = current.includes(dataClass) ? current.filter(c => c !== dataClass) : [...current, dataClass];
  }

  saveModel() {
    if (!this.model.providerId || !this.model.name.trim() || !this.model.modelId.trim()) { this.error.set('Sağlayıcıyı seçin, modelin adını ve kimliğini yazın.'); return; }
    const request = { ...this.model, name: this.model.name.trim(), modelId: this.model.modelId.trim() };
    this.saving.set(true); this.error.set(null); this.notice.set(null);
    this.ai.saveModel(this.modelId, request).pipe(takeUntilDestroyed(this.destroyRef), finalize(() => this.saving.set(false))).subscribe({
      next: saved => { this.notice.set(`${saved.name} kaydedildi.`); this.resetModel(); this.load(); },
      error: e => this.error.set(aiError(e, 'Model kaydedilemedi.'))
    });
  }

  test(model: AiModel) {
    this.testing.set(model.id);
    this.ai.testModel(model.id).pipe(takeUntilDestroyed(this.destroyRef), finalize(() => this.testing.set(null))).subscribe({
      next: result => this.tests.update(all => ({ ...all, [model.id]: result })),
      error: e => this.tests.update(all => ({ ...all, [model.id]: { ok: false, text: null, durationMs: null, error: aiError(e, 'Deneme yapılamadı.') } }))
    });
  }

  classes(list: AiDataClass[]) { return list.map(c => AI_DATA_CLASS_NAMES[c]).join(', ') || 'Hiçbiri'; }

  private emptyProvider(): AiProviderRequest {
    return { name: '', kind: 'OpenAiCompatible', baseUrl: DEFAULT_ADDRESS.OpenAiCompatible, apiKey: '', removeApiKey: false, isActive: true };
  }

  private emptyModel(): AiModelRequest {
    return { providerId: '', name: '', modelId: '', json: 'Full', canDisableThinking: false, promptCache: false, vision: false, inputPricePerMillion: 0,
      outputPricePerMillion: 0, cachedInputPricePerMillion: 0, allowedDataClasses: ['D0'], maxOutputTokens: 4000, isActive: true };
  }
}
