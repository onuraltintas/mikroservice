import { Component, inject, signal, ChangeDetectionStrategy } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Router, RouterLink } from '@angular/router';
import { LucideDynamicIcon } from '@lucide/angular';
import { SessionService, errorText } from '../../core/session.service';

@Component({
  selector: 'app-complete-profile',
  imports: [FormsModule, RouterLink, LucideDynamicIcon],
  changeDetection: ChangeDetectionStrategy.Eager,
  template: `
    <div class="max-w-lg mx-auto page">
      <div class="card card-pad stack">
        <span class="icon-tile m-member"><svg lucideIcon="user-round"></svg></span>
        <h1>Profilinizi tamamlayın</h1>
        <p class="muted">Adınız site yönetimine ve komşularınıza bu şekilde görünür. Telefonunuz yalnız yönetim tarafından görülür.</p>
        <form class="stack" (ngSubmit)="save()" #f="ngForm">
          <div class="field"><label for="n">Ad soyad</label><input id="n" name="n" class="input" required [(ngModel)]="fullName" autocomplete="name" /></div>
          <div class="field"><label for="p">Cep telefonu</label><input id="p" name="p" class="input" type="tel" [(ngModel)]="phone" autocomplete="tel" placeholder="05xx xxx xx xx" /></div>
          <label class="check"><input type="checkbox" name="k" [(ngModel)]="kvkk" required />
            <span><a routerLink="/yasal/kvkk" target="_blank">KVKK aydınlatma metnini</a> okudum; kişisel verilerimin site yönetimi için işlenmesini kabul ediyorum.</span></label>
          @if (error()) { <div class="alert alert-danger"><svg lucideIcon="circle-x"></svg><span>{{ error() }}</span></div> }
          <button class="btn btn-primary" [disabled]="busy() || !f.valid || !kvkk">Kaydet ve devam et<svg lucideIcon="arrow-right"></svg></button>
        </form>
      </div>
    </div>
  `
})
export class CompleteProfilePage {
  private readonly session = inject(SessionService);
  private readonly router = inject(Router);
  fullName = this.session.profile()?.fullName ?? '';
  phone = this.session.profile()?.phoneNumber ?? '';
  kvkk = false;
  readonly busy = signal(false);
  readonly error = signal<string | null>(null);

  save(): void {
    this.busy.set(true);
    this.session.completeProfile({ fullName: this.fullName.trim(), phoneNumber: this.phone.trim() || null, acceptKvkk: true, autoAcceptPendingInvitations: true }).subscribe({
      next: () => this.session.loadProperties().subscribe(() => this.router.navigateByUrl('/panel')),
      error: e => { this.busy.set(false); this.error.set(errorText(e)); }
    });
  }
}
