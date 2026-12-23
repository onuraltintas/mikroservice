import { HttpClient } from '@angular/common/http';
import { Component, inject, signal, ChangeDetectionStrategy } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { environment } from '../../environments/environment';
import { LearningSession, problem } from '../session';
import { LearningApi } from '../learning-api';
import { STAGES, stageName } from '../goal';
import { PASSWORD_RULE, passwordLooksValid } from '../signup-api';

interface Me { email: string; firstName: string; lastName: string; hasPassword?: boolean | null }

/** ADR-004: Profilim. The student's name and password (Identity, shared by every product). */
@Component({
  selector: 'mo-profile', standalone: true, imports: [FormsModule],
  template: `<h1>Profilim</h1>
    <p class="lead">Adın, öğretmenlerinin ve velinin gördüğü addır. Şifren bütün eduivme ürünlerinde aynıdır.</p>
    <p class="ok" role="status" [hidden]="!message()">{{ message() }}</p>
    @if (error()) { <p class="alert" role="alert">{{ error() }}</p> }
    @if (me(); as m) {
      <form class="card field" (ngSubmit)="saveName()" aria-labelledby="name-title">
        <h2 id="name-title">Ad ve soyad</h2>
        <p class="muted">E-posta: {{ m.email }}</p>
        <label>Ad<input name="firstName" autocomplete="given-name" maxlength="100" required [(ngModel)]="firstName"></label>
        <label>Soyad<input name="lastName" autocomplete="family-name" maxlength="100" required [(ngModel)]="lastName"></label>
        <div><button type="submit" class="primary" [disabled]="busy() || !firstName.trim() || !lastName.trim()">Kaydet</button></div>
      </form>
      <form class="card field" (ngSubmit)="saveGoal()" aria-labelledby="goal-title">
        <h2 id="goal-title">Ne için çalışıyorsun?</h2>
        <p class="muted">Seçtiğin derslerin konuları ana sayfanda ve Derslerim'de önde görünür; diğer derslerin de açık kalır.</p>
        <label>Hedefin<select name="stage" [(ngModel)]="stage">
          <option value="" disabled>Seç</option>
          @for (s of stages; track s.id) { <option [value]="s.id">{{ s.name }} ({{ s.hint }})</option> }
        </select></label>
        <div><button type="submit" [disabled]="busy() || !stage || stage === savedStage">Hedefimi kaydet</button></div>
      </form>
      <form class="card field" (ngSubmit)="changePassword()" aria-labelledby="password-title">
        <h2 id="password-title">Şifre</h2>
        @if (m.hasPassword === false) {
          <p class="muted">Hesabına Google ile giriyorsun; şifre belirlemek için giriş ekranındaki "Şifremi unuttum" bağlantısını kullanabilirsin.</p>
        } @else {
          <label>Şu anki şifren<input name="current" type="password" autocomplete="current-password" required [(ngModel)]="current"></label>
          <label>Yeni şifre<input name="next" type="password" autocomplete="new-password" minlength="8" required [(ngModel)]="next" aria-describedby="pw-hint"></label>
          <small id="pw-hint" class="muted">{{ rule }}</small>
          <label>Yeni şifre (tekrar)<input name="again" type="password" autocomplete="new-password" required [(ngModel)]="again"></label>
          <div><button type="submit" [disabled]="busy() || !current || !strong(next) || next !== again">Şifreyi değiştir</button></div>
          @if (next && !strong(next)) { <p class="muted" role="status">{{ rule }}</p> }
          @if (next && again && next !== again) { <p class="muted" role="status">İki yeni şifre aynı değil.</p> }
        }
      </form>
    } @else if (!error()) { <p class="muted" role="status">Profilin yükleniyor…</p> }`,
  changeDetection: ChangeDetectionStrategy.Eager,
  styles: [`form.card{margin-bottom:16px;max-width:520px}`]
})
export class ProfilePage {
  private readonly http = inject(HttpClient);
  private readonly session = inject(LearningSession);
  private readonly base = `${environment.apiUrl}/users/me`;
  readonly me = signal<Me | null>(null);
  readonly busy = signal(false);
  readonly error = signal('');
  readonly message = signal('');
  firstName = ''; lastName = ''; current = ''; next = ''; again = '';
  private readonly learning = inject(LearningApi);
  readonly stages = STAGES;
  /** 11.12.2026: the same rule as the sign-up (Identity's policy), with the sign. */
  readonly rule = PASSWORD_RULE;
  readonly strong = passwordLooksValid;
  stage = ''; savedStage = '';

  constructor() {
    this.learning.goal().subscribe({ next: goal => { this.stage = goal.stage ?? ''; this.savedStage = this.stage; }, error: () => undefined });
    this.http.get<Me>(this.base).subscribe({
      next: me => { this.me.set(me); this.firstName = me.firstName; this.lastName = me.lastName; },
      error: e => this.error.set(problem(e, 'Profilin yüklenemedi. Sayfayı yenileyip yeniden dene.'))
    });
  }

  saveGoal(): void {
    const stage = this.stage;
    this.run(this.learning.setGoal(stage), () => { this.savedStage = stage; this.message.set(`Hedefin kaydedildi: ${stageName(stage)}.`); }, 'Hedefin kaydedilemedi. Yeniden dene.');
  }

  saveName(): void {
    this.run(this.http.put<void>(this.base, { firstName: this.firstName.trim(), lastName: this.lastName.trim() }), () => {
      this.me.update(m => m && { ...m, firstName: this.firstName.trim(), lastName: this.lastName.trim() });
      this.message.set('Adın kaydedildi. Yeni ad bir sonraki girişte her yerde görünür.');
      void this.session.refresh();
    }, 'Adın kaydedilemedi.');
  }

  changePassword(): void {
    this.run(this.http.post<void>(`${this.base}/change-password`, { currentPassword: this.current, newPassword: this.next }), () => {
      this.current = ''; this.next = ''; this.again = '';
      this.message.set('Şifren değişti.');
    }, 'Şifre değiştirilemedi. Şu anki şifreni ve yeni şifrenin kurallarını kontrol et.');
  }

  private run(request: import('rxjs').Observable<void>, done: () => void, failure: string): void {
    this.busy.set(true); this.error.set(''); this.message.set('');
    request.subscribe({ next: () => { this.busy.set(false); done(); }, error: e => { this.busy.set(false); this.error.set(problem(e, failure)); } });
  }
}
