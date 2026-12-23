import { Component, inject, ChangeDetectionStrategy } from '@angular/core';
import { RouterOutlet } from '@angular/router';
import { LucideDynamicIcon } from '@lucide/angular';
import { ThemeService } from '../core/theme.service';
import { BrandComponent } from './brand.component';

@Component({
  selector: 'app-auth-layout',
  imports: [RouterOutlet, BrandComponent, LucideDynamicIcon],
  changeDetection: ChangeDetectionStrategy.Eager,
  template: `
    <div class="min-h-dvh grid lg:grid-cols-[1fr_minmax(0,34rem)]">
      <section class="hidden lg:flex flex-col justify-between p-12 text-white relative overflow-hidden"
               style="background: radial-gradient(800px circle at 0% 0%, #14B8A6 0%, transparent 55%), radial-gradient(700px circle at 100% 100%, #0369A1 0%, transparent 55%), #0F766E">
        <div class="relative z-10"><span class="inline-flex items-center gap-2 font-display font-extrabold text-xl">OnAl Site Takip</span></div>
        <div class="relative z-10 max-w-lg">
          <h2 class="!text-white text-4xl font-extrabold leading-tight">Aidattan rapora, sitenizin tüm işleri tek yerde.</h2>
          <ul class="mt-8 flex flex-col gap-4 text-white/90 font-medium">
            <li class="flex items-center gap-3"><svg lucideIcon="repeat" class="size-5"></svg>Aidatlar her ay kendiliğinden borçlandırılır</li>
            <li class="flex items-center gap-3"><svg lucideIcon="file-spreadsheet" class="size-5"></svg>Banka ekstresi yükleyin, ödemeler eşleşsin</li>
            <li class="flex items-center gap-3"><svg lucideIcon="credit-card" class="size-5"></svg>Sakinler kartla ya da havaleyle öder</li>
            <li class="flex items-center gap-3"><svg lucideIcon="shield-check" class="size-5"></svg>Değiştirilemez defter, denetçiye hazır raporlar</li>
          </ul>
        </div>
        <p class="relative z-10 text-sm text-white/70">OnAl Yazılım Otomasyon Eğitim ve Danışmanlık Ltd. Şti.</p>
        <svg class="absolute -right-24 -bottom-24 opacity-15" width="520" height="520" viewBox="0 0 40 40" aria-hidden="true">
          <path d="M9 19.5 20 10l11 9.5" fill="none" stroke="#fff" stroke-width="1.6" stroke-linecap="round" stroke-linejoin="round"/>
          <path d="m14.5 23.5 4 4 7.5-8" fill="none" stroke="#fff" stroke-width="1.6" stroke-linecap="round" stroke-linejoin="round"/>
        </svg>
      </section>
      <section class="flex flex-col px-5 py-6 sm:px-10">
        <div class="flex items-center justify-between">
          <app-brand />
          <button class="btn btn-ghost btn-icon" (click)="theme.toggle()" aria-label="Temayı değiştir"><svg [lucideIcon]="theme.mode() === 'dark' ? 'sun' : 'moon'"></svg></button>
        </div>
        <div class="flex-1 flex items-center justify-center py-8"><div class="w-full max-w-md page"><router-outlet /></div></div>
      </section>
    </div>
  `
})
export class AuthLayoutComponent { readonly theme = inject(ThemeService); }
