import { Component, effect, inject, input, signal, ChangeDetectionStrategy } from '@angular/core';
import { Router, RouterLink } from '@angular/router';
import { LearningApi, MyAssignment, MyAssignmentItem, percentText } from '../learning-api';
import { problem } from '../session';

/** One assignment: its items in order, the student's progress on each, and handing it in. */
@Component({
  selector: 'mo-assignment', standalone: true, imports: [RouterLink],
  template: `@if (data(); as d) {
      <nav class="crumbs" aria-label="Konum"><a routerLink="/odevlerim">Ödevlerim</a></nav>
      <h1>{{ d.assignment.title }}</h1>
      <p class="lead">{{ d.assignment.className }} · Son gün {{ date(d.assignment.dueAt) }}</p>
      @if (d.instructions) { <div class="card instructions"><h2>Öğretmeninin notu</h2><p>{{ d.instructions }}</p></div> }
      @if (error()) { <p class="alert" role="alert">{{ error() }}</p> }
      <ol class="stack items">
        @for (item of d.items; track item.id) {
          <li class="card row">
            <span class="name"><strong>{{ item.title }}</strong><br><span class="muted">{{ item.roleName }}</span></span>
            @if (item.done) { <span class="chip done">{{ item.percent !== null ? percent(item.percent) : 'Bitti' }}</span> }
            @if (d.assignment.isOpen) {
              @if (item.isTest) {
                @if (!item.done) { <button type="button" class="primary" (click)="startTest(item)" [disabled]="busy()">{{ item.sessionId ? 'Teste devam et' : 'Teste başla' }}</button> }
              } @else { <a class="button" [routerLink]="['/icerik', item.packageItemId]">{{ item.done ? 'Yeniden aç' : 'Aç' }}</a> }
            } @else if (item.isTest && item.sessionId && item.done) { <a class="button" [routerLink]="['/test', item.sessionId, 'sonuc']">Sonucu gör</a> }
          </li>
        }
      </ol>
      @if (d.assignment.status === 'Assigned') {
        <div class="card row submit">
          <span>{{ d.assignment.itemsDone }} / {{ d.assignment.items }} içerik bitti.@if (d.assignment.itemsDone < d.assignment.items) { Bitmeyenler de teslim edilir. }</span>
          <span class="spacer"></span>
          @if (confirming()) {
            <button type="button" (click)="confirming.set(false)">Vazgeç</button>
            <button type="button" class="primary" (click)="submit()" [disabled]="busy() || !d.assignment.isOpen">Teslim et</button>
          } @else { <button type="button" class="primary" (click)="confirming.set(true)" [disabled]="!d.assignment.isOpen">Ödevi teslim et</button> }
        </div>
      } @else {
        <div class="card">
          <p>Teslim ettin{{ d.assignment.late ? ' (geç)' : '' }}.
            @if (d.assignment.needsGrading) { Öğretmenin açık uçlu cevaplarını değerlendiriyor. } @else { Başarın {{ percent(d.assignment.percent) }}. }</p>
          @if (d.teacherNote) { <p><strong>Öğretmeninin notu:</strong> {{ d.teacherNote }}</p> }
        </div>
      }
    } @else if (error()) { <p class="alert" role="alert">{{ error() }}</p> } @else { <p class="muted" role="status">Ödev yükleniyor…</p> }`,
  changeDetection: ChangeDetectionStrategy.Eager,
  styles: [`.instructions h2{font-size:17px}.items{list-style:none;padding:0;margin:16px 0}.items .name{flex:1;min-width:12rem}.submit{margin-top:8px}`]
})
export class AssignmentPage {
  private readonly api = inject(LearningApi);
  private readonly router = inject(Router);
  readonly id = input.required<string>();
  readonly data = signal<MyAssignment | null>(null);
  readonly busy = signal(false);
  readonly confirming = signal(false);
  readonly error = signal('');
  readonly percent = percentText;

  constructor() { effect(() => this.load(this.id())); }

  date(value: string): string { return new Date(value).toLocaleString('tr-TR', { dateStyle: 'medium', timeStyle: 'short' }); }

  startTest(item: MyAssignmentItem): void {
    this.busy.set(true); this.error.set('');
    this.api.startAssignmentTest(this.id(), item.id).subscribe({
      next: session => { this.busy.set(false); void this.router.navigate(['/test', session.id]); },
      error: e => { this.busy.set(false); this.error.set(problem(e, 'Test başlatılamadı.')); }
    });
  }

  submit(): void {
    this.busy.set(true); this.error.set('');
    this.api.submitAssignment(this.id()).subscribe({
      next: () => { this.busy.set(false); this.confirming.set(false); this.load(this.id()); },
      error: e => { this.busy.set(false); this.error.set(problem(e, 'Ödev teslim edilemedi.')); }
    });
  }

  private load(id: string): void {
    this.api.assignment(id).subscribe({ next: d => this.data.set(d), error: e => this.error.set(problem(e, 'Ödev yüklenemedi.')) });
  }
}
