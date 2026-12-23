import { Component, ChangeDetectionStrategy } from '@angular/core';
import { RouterLink } from '@angular/router';
import { LucideDynamicIcon } from '@lucide/angular';

@Component({
  selector: 'app-not-found',
  imports: [RouterLink, LucideDynamicIcon],
  changeDetection: ChangeDetectionStrategy.Eager,
  template: `
    <div class="min-h-dvh grid place-items-center px-4">
      <div class="text-center stack items-center max-w-md page">
        <span class="icon-tile m-structure" style="width:4.5rem;height:4.5rem;border-radius:22px"><svg lucideIcon="map"></svg></span>
        <h1>Bu sayfa bulunamadı</h1>
        <p class="muted">Adres değişmiş ya da yanlış yazılmış olabilir.</p>
        <div class="row justify-center"><a routerLink="/" class="btn btn-secondary">Ana sayfa</a><a routerLink="/panel" class="btn btn-primary">Panele git</a></div>
      </div>
    </div>
  `
})
export class NotFoundPage {}
