import { ChangeDetectionStrategy, Component, DestroyRef, ElementRef, Injectable, afterRenderEffect, computed, inject, output, signal } from '@angular/core';
import { Location } from '@angular/common';
import { StaffWorkspaceRole, formatStaffPath } from './staff-location.service';

export interface StaffSectionItem { value: string; label: string; testId?: string }
export interface StaffSectionGroup { label: string; items: StaffSectionItem[] }
export interface StaffSectionMenu {
  role: StaffWorkspaceRole;
  /** Accessible name of the menu, for example "Kurum bölümleri". */
  label: string;
  groups: StaffSectionGroup[];
  active: () => string;
  /** False until the workspace can show its sections. */
  ready?: () => boolean;
  /** Changes the section unless unsaved work keeps the user where they are. */
  select: (value: string) => Promise<void>;
}

/** User decision 23.12.2026: the Koçluk sections live in the side menu; the open workspace says which ones there are. */
@Injectable({ providedIn: 'root' })
export class StaffSectionMenuService {
  private readonly registered = signal<StaffSectionMenu | null>(null);
  readonly menu = computed(() => { const menu = this.registered(); return menu && (menu.ready?.() ?? true) ? menu : null; });
  readonly activeLabel = computed(() => {
    const menu = this.menu(), active = menu?.active();
    return menu?.groups.flatMap(group => group.items).find(item => item.value === active)?.label ?? null;
  });

  /** The workspace's menu stays until the workspace is destroyed. */
  register(menu: StaffSectionMenu, destroyRef: DestroyRef): void {
    this.registered.set(menu);
    destroyRef.onDestroy(() => { if (this.registered() === menu) this.registered.set(null); });
  }
}

/** The sections of the open workspace as grouped links under the product in the side menu (on the phone: in the drawer). */
@Component({
  selector: 'staff-section-menu',
  standalone: true,
  template: `
    @if (service.menu(); as menu) {
      <nav [attr.aria-label]="menu.label">
        @for (group of menu.groups; track group.label; let index = $index) {
          <p class="group-label" [id]="'staff-sections-' + index">{{ group.label }}</p>
          <ul [attr.aria-labelledby]="'staff-sections-' + index">
            @for (item of group.items; track item.value) {
              <li><a [href]="href(menu, item.value)" [attr.data-testid]="item.testId ?? null"
                [attr.aria-current]="menu.active() === item.value ? 'page' : null" (click)="choose($event, item.value)">{{ item.label }}</a></li>
            }
          </ul>
        }
      </nav>
    }`,
  changeDetection: ChangeDetectionStrategy.OnPush,
  styles: [`
    :host { display: block; }
    nav { margin: 2px 0 10px 15px; padding-left: 8px; border-left: 1px solid var(--ds-line, var(--ui-border)); }
    .group-label { display: flex; align-items: center; gap: 7px; margin: 12px 8px 4px; color: var(--ui-text-muted); font-size: 13px; font-weight: 600; --dot: var(--ds-info, var(--ui-brand)); }
    .group-label::before { content: ''; width: 8px; height: 8px; flex: none; border-radius: 50%; background: var(--dot); }
    .group-label:nth-of-type(4n + 2) { --dot: var(--ui-success); }
    .group-label:nth-of-type(4n + 3) { --dot: var(--ds-violet, var(--ui-brand)); }
    .group-label:nth-of-type(4n + 4) { --dot: var(--ds-orange, var(--ui-warning)); }
    ul { display: grid; gap: 2px; margin: 0; padding: 0; list-style: none; }
    a { display: flex; align-items: center; min-height: 44px; padding: 6px 10px 6px 12px; border-radius: 10px; color: var(--ui-text); font-size: 14px; line-height: 1.3; text-decoration: none; transition: background .2s ease; }
    a:hover { background: color-mix(in srgb, var(--ui-surface) 60%, transparent); }
    a[aria-current] { background: var(--ui-surface); box-shadow: inset 3px 0 var(--ds-accent, var(--ui-brand)); font-weight: 600; }
    a:focus-visible { outline: 3px solid var(--ds-focus, var(--ui-border-strong)); outline-offset: -3px; }
    @media (prefers-reduced-motion: reduce) { a { transition: none; } }
  `]
})
export class StaffSectionMenuComponent {
  readonly service = inject(StaffSectionMenuService);
  readonly chosen = output<string>();
  private readonly location = inject(Location);
  private readonly host = inject<ElementRef<HTMLElement>>(ElementRef);

  constructor() {
    // The menu can be longer than the window: keep the open section in view without moving the page.
    afterRenderEffect(() => {
      this.service.menu()?.active();
      const link = this.host.nativeElement.querySelector<HTMLElement>('a[aria-current]');
      const side = this.host.nativeElement.closest<HTMLElement>('.sidebar');
      if (!link || !side) return;
      const at = link.getBoundingClientRect(), frame = side.getBoundingClientRect();
      if (at.bottom > frame.bottom) side.scrollTop += at.bottom - frame.bottom + 16;
      else if (at.top < frame.top) side.scrollTop -= frame.top - at.top + 16;
    });
  }

  href(menu: StaffSectionMenu, section: string): string {
    return this.location.prepareExternalUrl(formatStaffPath({ product: 'coaching', role: menu.role, section, id: null, week: null }));
  }

  choose(event: MouseEvent, value: string): void {
    // The browser opens a new tab or window itself.
    if (event.ctrlKey || event.metaKey || event.shiftKey) return;
    event.preventDefault();
    this.chosen.emit(value);
  }
}
