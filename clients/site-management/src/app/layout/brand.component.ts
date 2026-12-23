import { Component, input, ChangeDetectionStrategy } from '@angular/core';
import { RouterLink } from '@angular/router';

/** The OnAl Site Takip mark: a roof over a check, in the brand teal. */
@Component({
  selector: 'app-brand',
  imports: [RouterLink],
  changeDetection: ChangeDetectionStrategy.Eager,
  template: `
    <a [routerLink]="link()" class="inline-flex items-center gap-2.5 no-underline" style="text-decoration:none" aria-label="OnAl Site Takip ana sayfa">
      <svg width="34" height="34" viewBox="0 0 40 40" aria-hidden="true">
        <defs><linearGradient id="bg" x1="0" y1="0" x2="1" y2="1"><stop offset="0" stop-color="#14B8A6"/><stop offset="1" stop-color="#0F766E"/></linearGradient></defs>
        <rect width="40" height="40" rx="11" fill="url(#bg)"/>
        <path d="M9 19.5 20 10l11 9.5" fill="none" stroke="#fff" stroke-width="3" stroke-linecap="round" stroke-linejoin="round"/>
        <path d="m14.5 23.5 4 4 7.5-8" fill="none" stroke="#fff" stroke-width="3" stroke-linecap="round" stroke-linejoin="round"/>
      </svg>
      @if (!compact()) {
        <span class="leading-tight">
          <span class="block font-display font-extrabold text-[1.05rem]" style="color:var(--c-text)">OnAl <span style="color:var(--c-brand)">Site Takip</span></span>
          @if (tagline()) { <span class="block text-[0.7rem] muted font-semibold tracking-wide">{{ tagline() }}</span> }
        </span>
      }
    </a>
  `
})
export class BrandComponent {
  readonly link = input('/');
  readonly compact = input(false);
  readonly tagline = input<string | null>(null);
}
