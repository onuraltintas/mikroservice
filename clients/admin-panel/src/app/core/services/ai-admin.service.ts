import { HttpClient, HttpParams } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';
import { environment } from '../../../environments/environment';

/**
 * ADR-005 (09.12.2026): the "Yapay Zekâ" section talks only to ai-service (api/ai/v1). Providers, models, uses, prompts and
 * the usage record live there; nothing about a model is kept in another service or in the panel.
 */
export type AiProviderKind = 'OpenAiCompatible' | 'OpenAi' | 'Gemini' | 'Anthropic';
export type AiHosting = 'SelfHosted' | 'Cloud';
export type AiRoute = 'Local' | 'Api' | 'Auto';
export type AiDataClass = 'D0' | 'D1' | 'D2' | 'D3';
export type AiJsonSupport = 'None' | 'Limited' | 'Full';
export type AiPromptStatus = 'Draft' | 'Published' | 'Retired';

export interface AiMe { canManage: boolean; canEditPrompts: boolean; canPublishPrompts: boolean; canPublishMeasured?: boolean; canSeeUsage: boolean }
export interface AiProvider { id: string; name: string; kind: AiProviderKind; hosting: AiHosting; baseUrl: string; hasApiKey: boolean; isActive: boolean; updatedAt: string }
export interface AiProviderRequest { name: string; kind: AiProviderKind; baseUrl: string; apiKey: string | null; removeApiKey: boolean; isActive: boolean }
export interface AiModel {
  id: string; providerId: string; providerName: string; hosting: AiHosting; name: string; modelId: string; json: AiJsonSupport; canDisableThinking: boolean;
  promptCache: boolean; vision: boolean; inputPricePerMillion: number; outputPricePerMillion: number; cachedInputPricePerMillion: number;
  allowedDataClasses: AiDataClass[]; maxOutputTokens: number; isActive: boolean;
}
export type AiModelRequest = Omit<AiModel, 'id' | 'providerName' | 'hosting'>;
export interface AiModelTest { ok: boolean; text: string | null; durationMs: number | null; error: string | null }
export interface AiUse {
  id: string; key: string; name: string; ownerService: string; dataClass: AiDataClass; defaultRoute: AiRoute; models: string[]; maxOutputTokens: number;
  temperature: number; thinkingOff: boolean; jsonOutput: boolean; requiredPaths: string[]; ownerPaths: string[]; isActive: boolean; publishedPromptVersion: number | null;
  monthlyApiBudget: number | null; promptLocked: boolean;
}
export interface AiUseSettings {
  name: string; defaultRoute: AiRoute; models: string[]; maxOutputTokens: number; temperature: number; thinkingOff: boolean; jsonOutput: boolean;
  requiredPaths: string[]; isActive: boolean; monthlyApiBudget: number | null; promptLocked: boolean;
}
export interface AiPrompt {
  id: string; version: number; status: AiPromptStatus; systemText: string; userTemplate: string; variables: string[]; note: string | null;
  createdAt: string; publishedAt: string | null; variants?: AiPromptVariant[] | null;
}
export interface AiPromptVariant { modelId: string; systemText: string; userTemplate: string }
export interface AiUseModel { id: string; name: string; hosting: AiHosting }
export interface AiUsageRow {
  useKey: string; callerService: string; provider: string; model: string; hosting: AiHosting | null; calls: number; failed: number;
  inputTokens: number; outputTokens: number; cost: number;
}
export interface AiUsage {
  from: string; to: string; calls: number; failed: number; refused: number; inputTokens: number; outputTokens: number; cost: number; apiCost: number; rows: AiUsageRow[];
}

export interface AiSettings { monthlyApiBudget: number; localQueueLimit: number; jobConcurrency: number; monthStart: string; spent: number; localInFlight: number }
export type AiJobStatus = 'Queued' | 'Running' | 'Completed' | 'Failed' | 'Cancelled';
export interface AiJob {
  id: string; useKey: string; callerService: string; priority: 'Live' | 'Batch'; status: AiJobStatus; correlationId: string | null; createdAt: string;
  startedAt: string | null; finishedAt: string | null; errorCode: string | null; errorMessage: string | null;
}
export interface AiConversation {
  id: string; useKey: string; callerService: string; subject: string; institutionId: string | null; startedAt: string; lastMessageAt: string; messageCount: number;
  flagged: boolean; deleteAfter: string; postponeCount: number;
}
export interface AiConversationMessage { id: string; order: number; role: 'User' | 'Assistant'; text: string; at: string; model: string | null; hosting: AiHosting | null; sentMasked: boolean; categories: string[] }
export interface AiConversationDetail { conversation: AiConversation; messages: AiConversationMessage[] }
export interface AiAlert { id: string; kind: 'Moderation' | 'RetentionDigest'; conversationId: string | null; summary: string; at: string; open: boolean; reviewedAt: string | null; reviewNote: string | null }
export interface AiRetention { enabled: boolean; rawDays: number; flaggedDays: number; conversations: number; dueThisWeek: number; lastDigestAt: string | null }
export interface AiConversationSettings { studentTextToCloud: boolean; deploymentAllowsCloud: boolean; alertEmails: string[]; safeReply: string }
export interface AiInstitutionSetting { institutionId: string; name: string; studentTextToCloud: boolean; updatedAt: string | null }
export interface AiAccessLogEntry { at: string; userId: string | null; role: string; action: string; target: string | null; reason: string | null }
export const AI_CATEGORY_NAMES: Record<string, string> = {
  'kendine-zarar': 'Kendine zarar', siddet: 'Şiddet', istismar: 'İstismar ya da ihmal', kufur: 'Ağır hakaret', 'kisisel-bilgi': 'Kişisel bilgi'
};
export interface AiWorker { name: string; configured: boolean; ready: boolean; detail: string | null }
export interface AiJobPage { items: AiJob[]; queued: number; running: number }
export interface AiEvalCase { id: string; name: string; variables: Record<string, string>; mustContain: string[]; mustNotContain: string[]; isActive: boolean }
export interface AiEvalCaseRequest { name: string; variables: Record<string, string>; mustContain: string; mustNotContain: string; isActive: boolean }
export interface AiEvalRun {
  id: string; promptVersion: number; at: string; total: number; passed: number; allPassed: boolean; currentText: boolean; model: string;
  cases: { name: string; passed: boolean; problems: string[] }[];
}

/** ai-service answers a refusal as problem+json; "detail" is already a Turkish sentence for the person. */
export function aiError(error: unknown, fallback: string): string {
  const body = (error as { error?: { detail?: string; message?: string } } | null)?.error;
  return body?.detail ?? body?.message ?? fallback;
}

export const AI_HOSTING_NAMES: Record<AiHosting, string> = { SelfHosted: 'Kendi sunucumuz', Cloud: 'Bulut API' };
export const AI_ROUTE_NAMES: Record<AiRoute, string> = { Local: 'Yalnız kendi sunucumuz', Api: 'Yalnız bulut API', Auto: 'Otomatik (önce kendi sunucumuz)' };
export const AI_KIND_NAMES: Record<AiProviderKind, string> = {
  OpenAiCompatible: 'Yerel model sunucusu (vLLM, Ollama)', OpenAi: 'OpenAI (ChatGPT)', Gemini: 'Google Gemini', Anthropic: 'Anthropic Claude'
};
export const AI_DATA_CLASS_NAMES: Record<AiDataClass, string> = {
  D0: 'Kişisel veri yok', D1: 'Takma adlı veri', D2: 'Öğrencinin yazdığı metin', D3: 'Özel nitelikli veri (gönderilmez)'
};

@Injectable({ providedIn: 'root' })
export class AiAdminService {
  private readonly http = inject(HttpClient);
  private readonly root = `${environment.apiUrl}/ai/v1`;

  me(): Observable<AiMe> { return this.http.get<AiMe>(`${this.root}/me`); }

  providers(): Observable<AiProvider[]> { return this.http.get<AiProvider[]>(`${this.root}/providers`); }
  saveProvider(id: string | null, request: AiProviderRequest): Observable<AiProvider> {
    return id ? this.http.put<AiProvider>(`${this.root}/providers/${id}`, request) : this.http.post<AiProvider>(`${this.root}/providers`, request);
  }

  models(): Observable<AiModel[]> { return this.http.get<AiModel[]>(`${this.root}/models`); }
  saveModel(id: string | null, request: AiModelRequest): Observable<AiModel> {
    return id ? this.http.put<AiModel>(`${this.root}/models/${id}`, request) : this.http.post<AiModel>(`${this.root}/models`, request);
  }
  testModel(id: string): Observable<AiModelTest> { return this.http.post<AiModelTest>(`${this.root}/models/${id}/test`, {}); }

  uses(): Observable<AiUse[]> { return this.http.get<AiUse[]>(`${this.root}/uses`); }
  configureUse(id: string, settings: AiUseSettings): Observable<AiUse> { return this.http.put<AiUse>(`${this.root}/uses/${id}`, settings); }

  prompts(useId: string): Observable<AiPrompt[]> { return this.http.get<AiPrompt[]>(`${this.root}/uses/${useId}/prompts`); }
  useModels(useId: string): Observable<AiUseModel[]> { return this.http.get<AiUseModel[]>(`${this.root}/uses/${useId}/models`); }
  saveDraft(useId: string, draft: { systemText: string; userTemplate: string; note: string | null; variants?: AiPromptVariant[] }): Observable<AiPrompt> {
    return this.http.put<AiPrompt>(`${this.root}/uses/${useId}/prompts/draft`, draft);
  }
  publish(useId: string, version: number): Observable<AiPrompt> { return this.http.post<AiPrompt>(`${this.root}/uses/${useId}/prompts/${version}/publish`, {}); }

  settings(): Observable<AiSettings> { return this.http.get<AiSettings>(`${this.root}/settings`); }
  saveSettings(request: { monthlyApiBudget: number; localQueueLimit: number; jobConcurrency: number }): Observable<AiSettings> {
    return this.http.put<AiSettings>(`${this.root}/settings`, request);
  }

  conversations(flagged: boolean | null): Observable<AiConversation[]> {
    return this.http.get<AiConversation[]>(`${this.root}/conversations`, { params: flagged === null ? new HttpParams() : new HttpParams().set('flagged', flagged) });
  }
  conversation(id: string): Observable<AiConversationDetail> { return this.http.get<AiConversationDetail>(`${this.root}/conversations/${id}`); }
  keepAsExample(conversationId: string, messageId: string, name: string): Observable<{ id: string; name: string }> {
    return this.http.post<{ id: string; name: string }>(`${this.root}/conversations/${conversationId}/messages/${messageId}/eval-case`, { name });
  }
  alerts(open: boolean | null): Observable<AiAlert[]> {
    return this.http.get<AiAlert[]>(`${this.root}/alerts`, { params: open === null ? new HttpParams() : new HttpParams().set('open', open) });
  }
  reviewAlert(id: string, note: string | null): Observable<AiAlert> { return this.http.post<AiAlert>(`${this.root}/alerts/${id}/review`, { note }); }
  retention(): Observable<AiRetention> { return this.http.get<AiRetention>(`${this.root}/retention`); }
  postpone(conversationIds: string[] | null, reason: string): Observable<{ postponed: number }> {
    return this.http.post<{ postponed: number }>(`${this.root}/retention/postpone`, { conversationIds, reason });
  }
  switchRetention(enabled: boolean, reason: string): Observable<AiRetention> { return this.http.put<AiRetention>(`${this.root}/retention`, { enabled, reason }); }
  conversationSettings(): Observable<AiConversationSettings> { return this.http.get<AiConversationSettings>(`${this.root}/conversation-settings`); }
  saveConversationSettings(request: { studentTextToCloud: boolean; alertEmails: string; safeReply: string }): Observable<AiConversationSettings> {
    return this.http.put<AiConversationSettings>(`${this.root}/conversation-settings`, request);
  }
  institutions(): Observable<AiInstitutionSetting[]> { return this.http.get<AiInstitutionSetting[]>(`${this.root}/institutions`); }
  setInstitution(id: string, request: { name: string; studentTextToCloud: boolean; reason: string }): Observable<AiInstitutionSetting> {
    return this.http.put<AiInstitutionSetting>(`${this.root}/institutions/${id}`, request);
  }
  accessLog(): Observable<AiAccessLogEntry[]> { return this.http.get<AiAccessLogEntry[]>(`${this.root}/access-log`); }

  workers(): Observable<AiWorker[]> { return this.http.get<AiWorker[]>(`${this.root}/workers`); }

  jobs(status: AiJobStatus | null): Observable<AiJobPage> {
    return this.http.get<AiJobPage>(`${this.root}/jobs`, { params: status ? new HttpParams().set('status', status) : new HttpParams() });
  }
  cancelJob(id: string): Observable<AiJob> { return this.http.post<AiJob>(`${this.root}/jobs/${id}/cancel`, {}); }

  evalCases(useId: string): Observable<AiEvalCase[]> { return this.http.get<AiEvalCase[]>(`${this.root}/uses/${useId}/eval-cases`); }
  saveEvalCase(useId: string, id: string | null, request: AiEvalCaseRequest): Observable<AiEvalCase> {
    return id ? this.http.put<AiEvalCase>(`${this.root}/uses/${useId}/eval-cases/${id}`, request) : this.http.post<AiEvalCase>(`${this.root}/uses/${useId}/eval-cases`, request);
  }
  deleteEvalCase(useId: string, id: string): Observable<void> { return this.http.delete<void>(`${this.root}/uses/${useId}/eval-cases/${id}`); }
  evaluate(useId: string, version: number): Observable<AiEvalRun> { return this.http.post<AiEvalRun>(`${this.root}/uses/${useId}/prompts/${version}/evaluate`, {}); }
  exportUse(useId: string): Observable<unknown> { return this.http.get<unknown>(`${this.root}/uses/${useId}/export`); }
  importUse(file: unknown): Observable<AiUse> { return this.http.post<AiUse>(`${this.root}/uses/import`, file); }

  usage(from: string | null, to: string | null): Observable<AiUsage> {
    let params = new HttpParams();
    if (from) params = params.set('from', from);
    if (to) params = params.set('to', to);
    return this.http.get<AiUsage>(`${this.root}/usage`, { params });
  }
}
