import { Component, input, ChangeDetectionStrategy } from '@angular/core';

/** The maxkampüs mark (tools/brand/marks.py, "km"): the eduivme "i" over three course bars. */
@Component({
  selector: 'mk-brand-mark',
  standalone: true,
  template: `<svg [attr.width]="size()" [attr.height]="size()" viewBox="0 0 64 64" aria-hidden="true" focusable="false"><rect width="64" height="64" rx="15" fill="#3A2E14"></rect><rect x="27" y="27" width="10" height="20" rx="5" fill="#FFFFFF"></rect><path d="M24 20c3-6 9-9 14-8" fill="none" stroke="#F2B33D" stroke-width="2.5" stroke-linecap="round" opacity="0.6"></path><circle cx="40" cy="14" r="6.5" fill="#F2B33D"></circle><rect x="18" y="50" width="7" height="4" rx="2" fill="#F2B33D"></rect><rect x="28.5" y="50" width="7" height="4" rx="2" fill="#F2B33D"></rect><rect x="39" y="50" width="7" height="4" rx="2" fill="#F2B33D" opacity="0.45"></rect></svg>`,
  changeDetection: ChangeDetectionStrategy.Eager,
  styles: `:host { display: inline-flex; flex: none; }`
})
export class BrandMarkComponent {
  readonly size = input(36);
}
