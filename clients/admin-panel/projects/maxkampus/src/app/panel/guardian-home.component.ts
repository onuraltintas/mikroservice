import { Component, OnInit, computed, inject, signal } from '@angular/core';
import { GuardianChild, MaxkampusApi } from '../core/api';
import { problemText } from '../core/problem';
import { Seo } from '../core/seo';
import { PanelFrameComponent } from './panel-frame.component';

const RELATIONSHIPS: Record<string, string> = {
  Parent: 'Veli', Mother: 'Anne', Father: 'Baba', LegalGuardian: 'Yasal vasi', Other: 'Yakını'
};

/** The children grouped by institution, institutions and children in Turkish alphabetical order. */
export function childrenByInstitution(children: GuardianChild[]): { workspaceName: string; children: GuardianChild[] }[] {
  const groups = new Map<string, { workspaceName: string; children: GuardianChild[] }>();
  for (const child of children) {
    const group = groups.get(child.workspaceId) ?? { workspaceName: child.workspaceName, children: [] };
    group.children.push(child);
    groups.set(child.workspaceId, group);
  }
  const order = (a: string, b: string) => a.localeCompare(b, 'tr');
  return [...groups.values()]
    .map(group => ({ ...group, children: [...group.children].sort((a, b) => order(a.studentName, b.studentName)) }))
    .sort((a, b) => order(a.workspaceName, b.workspaceName));
}

export const relationshipText = (value: string) => RELATIONSHIPS[value] ?? 'Veli';

/**
 * /veli (veli planı Aşama 3, 18.12.2026): the children an institution linked to the guardian's account.
 * The schedule, attendance, homework and announcements come with the guardian panel (Aşama 4).
 */
@Component({
  selector: 'mk-guardian-home',
  standalone: true,
  imports: [PanelFrameComponent],
  template: `
    <mk-panel-frame>
      <div class="mk-wrap page">
        <header class="head">
          <h1>Çocuklarım</h1>
          <p class="mk-muted">Kurumların hesabınıza bağladığı öğrenciler burada. Ders programı, yoklama ve ödevler yakında bu sayfada olacak;
            o zamana kadar kurumunuzun e-postaları gelmeye devam eder.</p>
        </header>
        @if (loading()) { <p class="mk-status" role="status"><span class="ds-spinner" aria-hidden="true"></span> Yükleniyor</p> }
        @else if (error()) { <p class="ds-alert" role="alert">{{ error() }}</p> }
        @else {
          @for (group of groups(); track group.workspaceName) {
            <section class="group" [attr.aria-label]="group.workspaceName">
              <h2>{{ group.workspaceName }}</h2>
              <ul>
                @for (child of group.children; track child.studentId) {
                  <li><strong>{{ child.studentName }}</strong><span class="mk-muted">{{ relation(child.relationship) }}</span></li>
                }
              </ul>
            </section>
          } @empty {
            <p class="empty">Hesabınıza bağlı öğrenci yok. Kurum bağlantıyı kaldırmış olabilir; kurumunuzla iletişime geçin.</p>
          }
        }
      </div>
    </mk-panel-frame>
  `,
  styles: `
    .page { padding-top: 28px; padding-bottom: 48px; max-width: 760px; }
    .head { display: flex; flex-direction: column; gap: 8px; margin-bottom: 24px; }
    h1 { margin: 0; font-size: 30px; } .head p { margin: 0; max-width: 46em; }
    .group { margin-bottom: 20px; padding: 16px 18px; border: 1px solid var(--ds-line); border-radius: 14px; background: var(--ds-surface); }
    h2 { margin: 0 0 10px; font-size: 18px; }
    ul { list-style: none; margin: 0; padding: 0; display: grid; gap: 8px; }
    li { display: flex; justify-content: space-between; gap: 12px; flex-wrap: wrap; }
    .empty { padding: 16px 18px; border-radius: 14px; background: var(--mk-soft); color: var(--mk-on-soft); }
  `
})
export class GuardianHomeComponent implements OnInit {
  private readonly api = inject(MaxkampusApi);
  private readonly seo = inject(Seo);
  private readonly children = signal<GuardianChild[]>([]);
  readonly groups = computed(() => childrenByInstitution(this.children()));
  readonly loading = signal(true);
  readonly error = signal('');
  readonly relation = relationshipText;

  async ngOnInit(): Promise<void> {
    this.seo.set({ title: 'Çocuklarım', path: '/veli', noindex: true });
    try { this.children.set(await this.api.guardianChildren()); }
    catch (error) { this.error.set(problemText(error, 'Liste yüklenemedi. Sayfayı yenileyin.')); }
    finally { this.loading.set(false); }
  }
}
