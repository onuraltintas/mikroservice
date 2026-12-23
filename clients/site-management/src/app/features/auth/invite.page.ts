import { HttpClient } from '@angular/common/http';
import { Component, OnInit, inject, input, signal, ChangeDetectionStrategy } from '@angular/core';
import { Router, RouterLink } from '@angular/router';
import { LucideDynamicIcon } from '@lucide/angular';
import { ROLE_LABEL } from '../../core/models';
import { SessionService, errorText } from '../../core/session.service';
import { ToastService } from '../../core/toast.service';
import { TrDatePipe } from '../../ui/pipes';

interface Preview { isValid: boolean; error?: string | null; propertyName?: string | null; maskedEmail?: string | null; role?: number | null; expiresAtUtc?: string | null; }

@Component({
  selector: 'app-invite',
  imports: [RouterLink, LucideDynamicIcon, TrDatePipe],
  changeDetection: ChangeDetectionStrategy.Eager,
  template: `
    @if (!preview()) {
      <div class="stack"><div class="skeleton h-8 w-2/3"></div><div class="skeleton h-24"></div></div>
    } @else if (!preview()!.isValid) {
      <div class="text-center stack items-center">
        <span class="icon-tile m-ticket" style="width:4rem;height:4rem;border-radius:20px"><svg lucideIcon="circle-x"></svg></span>
        <h1>Davet geçersiz</h1><p class="muted">{{ preview()!.error || 'Davetin süresi dolmuş ya da iptal edilmiş. Site yöneticinizden yeni davet isteyin.' }}</p>
      </div>
    } @else {
      <div class="stack">
        <span class="chip chip-brand self-start"><svg lucideIcon="sparkles" class="size-3.5"></svg>{{ role() }}</span>
        <h1>{{ preview()!.propertyName }}</h1>
        <p class="text-2"><strong>{{ preview()!.maskedEmail }}</strong> adresi için bu siteye <strong>{{ role() }}</strong> olarak davet edildiniz.
          Davet {{ preview()!.expiresAtUtc | trDate }} tarihine kadar geçerli.</p>
        @if (session.signedIn()) {
          <button class="btn btn-primary btn-block" (click)="accept()" [disabled]="busy()"><svg lucideIcon="door-open"></svg>Daveti kabul et</button>
          <p class="hint text-center">Davet e-postası hangi adrese geldiyse o hesapla giriş yapmış olmalısınız.</p>
        } @else {
          <a class="btn btn-primary btn-block" routerLink="/kayit" [queryParams]="{ invite: token() }"><svg lucideIcon="user-plus"></svg>Hesap açıp katıl</a>
          <a class="btn btn-secondary btn-block" routerLink="/giris" [queryParams]="{ invite: token() }"><svg lucideIcon="log-in"></svg>Hesabım var, giriş yap</a>
        }
      </div>
    }
  `
})
export class InvitePage implements OnInit {
  readonly session = inject(SessionService);
  private readonly http = inject(HttpClient);
  private readonly router = inject(Router);
  private readonly toast = inject(ToastService);
  readonly token = input.required<string>();
  readonly preview = signal<Preview | null>(null);
  readonly busy = signal(false);
  role(): string { return ROLE_LABEL[this.preview()?.role ?? 0] ?? 'üye'; }

  ngOnInit(): void {
    this.http.get<Preview>(`/api/site-management/v1/public/invitations/${encodeURIComponent(this.token())}/preview`)
      .subscribe({ next: p => this.preview.set(p), error: () => this.preview.set({ isValid: false }) });
  }

  accept(): void {
    this.busy.set(true);
    this.http.post<{ propertyId: string }>(`/api/site-management/v1/invitations/${encodeURIComponent(this.token())}/accept`, {}).subscribe({
      next: r => this.session.loadProperties().subscribe(() => { this.session.select(r.propertyId); this.toast.success('Siteye katıldınız.'); this.router.navigateByUrl('/panel'); }),
      error: e => { this.busy.set(false); this.toast.error(errorText(e)); }
    });
  }
}
