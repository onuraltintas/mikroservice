import { ChangeDetectionStrategy, Component, DestroyRef, ElementRef, Injectable, afterRenderEffect, computed, effect, inject, output, signal } from '@angular/core';
import { Location } from '@angular/common';
import { CoachingIcon, CoachingIconComponent } from '../../../../../src/app/features/coaching-portal/coaching-icon.component';
import { StaffWorkspaceRole, formatStaffPath } from './staff-location.service';

export interface StaffSectionItem { value: string; label: string; testId?: string }
export interface StaffSectionGroup { label: string; icon: CoachingIcon; items: StaffSectionItem[] }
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

/**
 * The sections of the open workspace under the product in the side menu (on the phone: in the drawer). User decision
 * 24.12.2026: the groups open and close, one at a time, so the menu stays short; a closed group names the open section.
 */
@Component({
  selector: 'staff-section-menu',
  standalone: true,
  imports: [CoachingIconComponent],
  template: `
    @if (service.menu(); as menu) {
      <nav [attr.aria-label]="menu.label">
        @for (group of menu.groups; track group.label; let index = $index) {
          @let open = openGroup() === group.label;
          @let here = activeIn(group, menu.active());
          <div class="group" [class.open]="open" [class.here]="!!here">
            <button type="button" class="group-toggle" [attr.aria-expanded]="open" [attr.aria-controls]="'staff-sections-' + index" (click)="toggle(group.label)">
              <span class="tile" aria-hidden="true"><app-coaching-icon [name]="group.icon" /></span>
              <span class="group-text"><span class="group-label">{{ group.label }}</span>@if (here && !open) { <small>{{ here }}</small> }</span>
              <svg class="chevron" viewBox="0 0 20 20" fill="none" stroke="currentColor" stroke-width="1.8" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true"><path d="m6 8 4 4 4-4" /></svg>
            </button>
            <div class="panel" [id]="'staff-sections-' + index" [attr.inert]="open ? null : ''" (transitionend)="revealActive()">
              <ul [attr.aria-label]="group.label">
                @for (item of group.items; track item.value) {
                  <li><a [href]="href(menu, item.value)" [attr.data-testid]="item.testId ?? null"
                    [attr.aria-current]="menu.active() === item.value ? 'page' : null" (click)="choose($event, item.value)">{{ item.label }}</a></li>
                }
              </ul>
            </div>
          </div>
        }
      </nav>
    }`,
  changeDetection: ChangeDetectionStrategy.OnPush,
  styles: [`
    :host { display: block; }
    nav { display: grid; gap: 2px; padding: 6px; border-top: 1px solid var(--ds-line, var(--ui-border)); }
    .group { --tone: var(--ds-info, var(--ui-brand)); --tone-soft: var(--ds-info-soft, var(--ui-brand-soft)); }
    .group:nth-of-type(4n + 2) { --tone: var(--ui-success); --tone-soft: var(--ui-success-soft); }
    .group:nth-of-type(4n + 3) { --tone: var(--ds-violet, var(--ui-brand)); --tone-soft: var(--ds-violet-soft, var(--ui-brand-soft)); }
    .group:nth-of-type(4n + 4) { --tone: var(--ds-orange, var(--ui-warning)); --tone-soft: var(--ds-orange-soft, var(--ui-warning-soft)); }
    .group-toggle { display: flex; align-items: center; gap: 10px; width: 100%; min-height: 48px; padding: 6px 8px; border: 0; border-radius: 10px;
      background: transparent; color: var(--ui-text); font: inherit; text-align: left; cursor: pointer; transition: background .18s ease; }
    .group-toggle:hover, a:hover { background: color-mix(in srgb, var(--ui-page) 70%, transparent); }
    .tile { display: grid; place-items: center; flex: none; width: 32px; height: 32px; border-radius: 9px; background: var(--tone-soft); color: var(--tone); font-size: 14px; }
    .group-text { display: grid; flex: 1; min-width: 0; gap: 1px; }
    .group-label { font-size: 14px; font-weight: 600; line-height: 1.3; }
    .group-text small { overflow: hidden; color: var(--ui-text-muted); font-size: 12px; line-height: 1.3; text-overflow: ellipsis; white-space: nowrap; }
    .chevron { flex: none; width: 18px; height: 18px; color: var(--ui-text-muted); transition: transform .22s ease; }
    .open .chevron { transform: rotate(180deg); }
    .panel { display: grid; grid-template-rows: 0fr; visibility: hidden; transition: grid-template-rows .22s cubic-bezier(.2, .8, .2, 1), visibility 0s .22s; }
    .open .panel { grid-template-rows: 1fr; visibility: visible; transition: grid-template-rows .22s cubic-bezier(.2, .8, .2, 1), visibility 0s; }
    ul { min-height: 0; margin: 0; padding: 0; overflow: hidden; list-style: none; }
    li:last-child { padding-bottom: 6px; }
    /* The labels line up with the group's name: tile (32) + gap (10) + padding (8). */
    a { position: relative; display: flex; align-items: center; min-height: 44px; padding: 6px 10px 6px 50px; border-radius: 10px; color: var(--ui-text-muted);
      font-size: 14px; line-height: 1.3; text-decoration: none; transition: background .18s ease, color .18s ease; }
    a:hover { color: var(--ui-text); }
    a[aria-current] { background: var(--ui-page); color: var(--ui-text); font-weight: 600; }
    a[aria-current]::before { content: ''; position: absolute; left: 22px; width: 4px; height: 20px; border-radius: 2px; background: var(--ds-accent, var(--ui-brand)); }
    .group-toggle:focus-visible, a:focus-visible { outline: 3px solid var(--ds-focus, var(--ui-border-strong)); outline-offset: -3px; }
    @media (prefers-reduced-motion: reduce) { .group-toggle, .chevron, .panel, .open .panel, a { transition: none; } }
  `]
})
export class StaffSectionMenuComponent {
  readonly service = inject(StaffSectionMenuService);
  readonly chosen = output<string>();
  readonly openGroup = signal<string | null>(null);
  private readonly location = inject(Location);
  private readonly host = inject<ElementRef<HTMLElement>>(ElementRef);

  constructor() {
    // The open section's group is open at first and whenever the section changes, however it was reached.
    effect(() => {
      const menu = this.service.menu(), active = menu?.active();
      const group = menu?.groups.find(item => item.items.some(section => section.value === active));
      if (group) this.openGroup.set(group.label);
    });
    afterRenderEffect(() => { this.service.menu()?.active(); this.revealActive(); });
  }

  activeIn(group: StaffSectionGroup, active: string): string | null {
    return group.items.find(item => item.value === active)?.label ?? null;
  }

  toggle(group: string): void { this.openGroup.update(open => open === group ? null : group); }

  /** The menu can be longer than the window: keep the open section in view without moving the page. */
  revealActive(): void {
    const link = this.host.nativeElement.querySelector<HTMLElement>('.open a[aria-current]');
    const side = this.host.nativeElement.closest<HTMLElement>('.sidebar');
    if (!link || !side) return;
    const at = link.getBoundingClientRect(), frame = side.getBoundingClientRect();
    if (at.bottom > frame.bottom) side.scrollTop += at.bottom - frame.bottom + 16;
    else if (at.top < frame.top) side.scrollTop -= frame.top - at.top + 16;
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
