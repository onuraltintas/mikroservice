import { Component, Injectable, inject, output, ChangeDetectionStrategy } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { GoogleSigninButtonModule, SocialAuthService } from '@abacritt/angularx-social-login';

/** ID tokens already handed over: the library replays its last sign-in to every new subscriber. */
const used = new Set<string>();

/** Google's own "Google ile devam et" button (no One Tap), as on maxkampüs. Emits the ID token Identity checks, once. */
@Component({
  selector: 'mo-google-button', standalone: true, imports: [GoogleSigninButtonModule],
  template: `<div class="google"><asl-google-signin-button type="standard" size="large" text="continue_with" shape="rectangular" logo_alignment="center" [width]="320" /></div>`,
  changeDetection: ChangeDetectionStrategy.Eager,
  styles: `.google { display: flex; justify-content: center; min-height: 44px; }`
})
export class GoogleButtonComponent {
  readonly token = output<string>();
  constructor() {
    inject(SocialAuthService).authState.pipe(takeUntilDestroyed()).subscribe(user => {
      if (!user?.idToken || used.has(user.idToken)) return;
      used.add(user.idToken);
      this.token.emit(user.idToken);
    });
  }
}

const KEY = 'maxogren.google-signup';

/** A new Google account's registration token between the Google step and /kayit/google, kept across a reload. */
@Injectable({ providedIn: 'root' })
export class GoogleSignup {
  start(token: string): void { try { globalThis.sessionStorage?.setItem(KEY, token); } catch { /* private mode */ } }
  token(): string | null { try { return globalThis.sessionStorage?.getItem(KEY) ?? null; } catch { return null; } }
  clear(): void { try { globalThis.sessionStorage?.removeItem(KEY); } catch { /* private mode */ } }
}
