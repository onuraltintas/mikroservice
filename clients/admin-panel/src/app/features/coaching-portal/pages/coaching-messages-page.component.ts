import { Component, inject, ChangeDetectionStrategy } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { map } from 'rxjs';
import { AuthService, hasRole } from '../../../core/auth/auth.service';
import { environment } from '../../../../environments/environment';
import { CoachingMessagesComponent } from '../../../../../shared/coaching-messages.component';
import { CoachingMessagesUnreadService } from '../../../core/services/coaching-messages-unread.service';

/** Roadmap O3: a student's or parent's messages with teachers (a parent's also with the institution); the open conversation is kept in the address. */
@Component({
  selector: 'app-coaching-messages-page', standalone: true, imports: [CoachingMessagesComponent, RouterLink],
  template: `
    <div class="cs-messages-page">
      <h1 class="cs-page-h1">Mesajlar</h1>
      <p class="intro">{{ intro }}</p>
      @if (role === 'Parent') { <p class="intro"><a routerLink="/coaching-portal/parent/announcements" data-testid="announcements-link">Kurum duyurularını gör</a></p> }
      <edu-coaching-messages [apiUrl]="apiUrl" [viewerRole]="role" [selectedId]="selectedId()" (selectedIdChange)="go($event)" (unreadChange)="unreadChanged()" />
    </div>`,
  changeDetection: ChangeDetectionStrategy.Eager,
  styles: [`.cs-messages-page{max-width:1100px}.cs-page-h1{margin:0 0 var(--coaching-space-1);font-size:var(--coaching-text-xl, 1.5rem);font-weight:800;color:var(--ui-text)}.intro a{display:inline-flex;align-items:center;min-height:44px;color:var(--ui-brand-text);font-weight:650}.intro{margin:0 0 var(--coaching-space-4);color:var(--ui-text-muted);font-size:var(--coaching-text-sm)}`]
})
export class CoachingMessagesPageComponent {
  readonly apiUrl = environment.apiUrl;
  private readonly router = inject(Router);
  private readonly profile = inject(AuthService).userProfile();
  readonly role: 'Student' | 'Parent' = hasRole(this.profile, 'Parent') && !hasRole(this.profile, 'Student') ? 'Parent' : 'Student';
  readonly intro = this.role === 'Parent'
    ? 'Çocuğunun öğretmenlerine ve kurumuna buradan yaz. Mesajlar 2 yıl saklanır, kurumun gerekirse okuyabilir.'
    : 'Öğretmenlerine buradan yaz. Mesajlar 2 yıl saklanır, kurumun gerekirse okuyabilir.';
  readonly selectedId = toSignal(inject(ActivatedRoute).paramMap.pipe(map(params => params.get('conversationId'))), { initialValue: null });

  private readonly unread = inject(CoachingMessagesUnreadService);

  /** Review of PR 122: a conversation was read (also one opened from the bell): the Mesajlar badge is asked again now. */
  unreadChanged() { this.unread.refresh({ force: true }); }

  go(id: string | null) {
    void this.router.navigate(id ? ['/coaching-portal/messages', id] : ['/coaching-portal/messages']);
  }
}
