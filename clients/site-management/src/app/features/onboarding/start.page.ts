import { Component, inject, ChangeDetectionStrategy } from '@angular/core';
import { RouterLink } from '@angular/router';
import { LucideDynamicIcon } from '@lucide/angular';
import { SessionService } from '../../core/session.service';

@Component({
  selector: 'app-start',
  imports: [RouterLink, LucideDynamicIcon],
  changeDetection: ChangeDetectionStrategy.Eager,
  template: `
    <div class="max-w-3xl mx-auto page">
      <div class="text-center stack items-center">
        <h1>Merhaba {{ session.firstName() }}, nasıl başlayalım?</h1>
        <p class="muted max-w-xl">Henüz bir siteye bağlı değilsiniz. Yöneticiyseniz sitenizi birkaç dakikada kurun; sakinseniz sitenize katılın.</p>
      </div>
      <div class="grid md:grid-cols-2 gap-4 mt-4 stagger">
        <a routerLink="/panel/kurulum" class="card card-pad card-hover card-accent m-finance stack" style="text-decoration:none;color:inherit">
          <span class="icon-tile"><svg lucideIcon="building-complex"></svg></span>
          <h2>Sitemi kuruyorum</h2>
          <p class="muted">Bloklar, daireler, kasa ve banka hesabı. 30 gün ücretsiz; sonra daire sayısına göre plan.</p>
          <span class="row font-bold" style="color:var(--c-brand)">Kuruluma başla<svg lucideIcon="arrow-right" class="size-4"></svg></span>
        </a>
        <a routerLink="/panel/katil" class="card card-pad card-hover card-accent m-member stack" style="text-decoration:none;color:inherit">
          <span class="icon-tile"><svg lucideIcon="door-open"></svg></span>
          <h2>Siteme katılıyorum</h2>
          <p class="muted">Kat maliki ya da kiracıyım. Yöneticinin verdiği katılım koduyla ya da sitenin adıyla başvurun.</p>
          <span class="row font-bold" style="color:var(--c-m-member)">Katılım isteği gönder<svg lucideIcon="arrow-right" class="size-4"></svg></span>
        </a>
      </div>
      @if ((session.profile()?.pendingInvitationCount ?? 0) > 0) {
        <div class="alert alert-success mt-2"><svg lucideIcon="mail"></svg><span>Size gönderilmiş {{ session.profile()!.pendingInvitationCount }} davet var. E-postanızdaki bağlantıyla kabul edebilirsiniz.</span></div>
      }
    </div>
  `
})
export class StartPage { readonly session = inject(SessionService); }
