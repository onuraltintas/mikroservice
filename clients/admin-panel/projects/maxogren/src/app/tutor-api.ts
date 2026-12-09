import { HttpClient } from '@angular/common/http';
import { Injectable, computed, inject, signal } from '@angular/core';
import { Observable, tap } from 'rxjs';
import { environment } from '../environments/environment';
import { LearningSession } from './session';

// ADR-005 A4: "Çalışma yardımcısı" (learning-service /tutor; the words are kept and erased by ai-service).
export interface TutorStatus { enabled: boolean; consented: boolean; consentVersion: string }
export interface TutorStarted { conversationId: string; topicId: string; topicName: string }
export interface TutorReply { reply: string; blocked: boolean }
/** code: Learning.TutorUnavailable, Learning.TutorBroken, Learning.TutorConsent, Learning.TutorFailed, Learning.TutorText. */
export class TutorError extends Error { constructor(readonly code: string, message: string) { super(message); } }

/** Reads server-sent events from a text stream: calls back with each event's name and JSON data. */
export async function readEvents(body: ReadableStream<Uint8Array>, onEvent: (name: string, data: unknown) => void): Promise<void> {
  const reader = body.getReader(); const decoder = new TextDecoder(); let buffer = '';
  for (;;) {
    const { done, value } = await reader.read();
    buffer += decoder.decode(value ?? new Uint8Array(), { stream: !done });
    let end: number;
    while ((end = buffer.indexOf('\n\n')) >= 0) {
      const block = buffer.slice(0, end); buffer = buffer.slice(end + 2);
      const name = /^event: (.*)$/m.exec(block)?.[1] ?? 'message';
      const data = /^data: (.*)$/m.exec(block)?.[1];
      if (data !== undefined) onEvent(name, JSON.parse(data));
    }
    if (done) return;
  }
}

@Injectable({ providedIn: 'root' })
export class TutorApi {
  private readonly http = inject(HttpClient);
  private readonly session = inject(LearningSession);
  private readonly root = `${environment.apiUrl}/learning/v1/tutor`;
  private readonly state = signal<TutorStatus | null>(null);
  readonly status = computed(() => this.state());
  /** The menu shows the helper only where ai-service is configured. */
  readonly enabled = computed(() => this.state()?.enabled === true);

  load(): Observable<TutorStatus> { return this.http.get<TutorStatus>(this.root).pipe(tap(s => this.state.set(s))); }
  consent(version: string): Observable<TutorStatus> { return this.http.post<TutorStatus>(`${this.root}/consent`, { version }).pipe(tap(s => this.state.set(s))); }
  withdraw(): Observable<TutorStatus> { return this.http.delete<TutorStatus>(`${this.root}/consent`).pipe(tap(s => this.state.set(s))); }
  start(topicId: string): Observable<TutorStarted> { return this.http.post<TutorStarted>(`${this.root}/conversations`, { topicId }); }

  /** Sends a message; onText gets the reply piece by piece. Rejects with TutorError. */
  async say(conversationId: string, text: string, onText: (piece: string) => void): Promise<TutorReply> {
    let response: Response;
    try {
      response = await fetch(`${this.root}/conversations/${conversationId}/messages`, {
        method: 'POST', headers: { 'Content-Type': 'application/json', Authorization: `Bearer ${this.session.accessToken()}` }, body: JSON.stringify({ text })
      });
    } catch { throw new TutorError('Learning.TutorUnavailable', 'Sunucuya ulaşılamadı. Bağlantını denetleyip yeniden dene.'); }
    if (!response.ok || !response.body) {
      const problem = await response.json().catch(() => null) as { code?: string; message?: string } | null;
      throw new TutorError(problem?.code ?? (response.status === 404 ? 'Learning.TutorGone' : 'Learning.TutorFailed'),
        problem?.message ?? (response.status === 404 ? 'Bu konuşma artık açık değil. Konu sayfasından yeniden başlat.' : 'Çalışma yardımcısı yanıt veremedi. Biraz sonra yeniden dene.'));
    }
    let reply: TutorReply | null = null; let failure: TutorError | null = null;
    await readEvents(response.body, (name, data) => {
      if (name === 'delta') onText((data as { text: string }).text);
      else if (name === 'done') reply = data as TutorReply;
      else if (name === 'error') { const e = data as { code: string; message: string }; failure = new TutorError(e.code, e.message); }
    }).catch(() => { failure = new TutorError('Learning.TutorBroken', 'Yanıt yarıda kesildi. Yeniden dene.'); });
    if (failure) throw failure;
    if (!reply) throw new TutorError('Learning.TutorBroken', 'Yanıt yarıda kesildi. Yeniden dene.');
    return reply;
  }
}
