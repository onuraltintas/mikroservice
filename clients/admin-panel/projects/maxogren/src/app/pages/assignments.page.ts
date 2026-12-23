import { Component, inject, signal, ChangeDetectionStrategy } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { forkJoin } from 'rxjs';
import { LearningApi, MyAssignmentRow, StudentClass, percentText } from '../learning-api';
import { problem } from '../session';

/** Ödevlerim: assignments from the student's teachers, and joining a class with its code. */
@Component({
  selector: 'mo-assignments', standalone: true, imports: [FormsModule, RouterLink],
  template: `<h1>Ödevlerim</h1>
    <p class="lead">Öğretmenlerinin verdiği ödevler burada. Bir sınıfa katılmak için öğretmeninden aldığın kodu gir.</p>
    @if (error()) { <p class="alert" role="alert">{{ error() }}</p> }
    @if (message()) { <p class="ok" role="status">{{ message() }}</p> }
    <form class="card row join" (ngSubmit)="join()">
      <label class="code">Sınıf kodu<input name="code" autocomplete="off" maxlength="12" [(ngModel)]="code" placeholder="ABCD2345"></label>
      <button type="submit" class="primary" [disabled]="busy() || code.trim().length < 8">Sınıfa katıl</button>
      @if (classes().length) { <span class="muted">Sınıfların: {{ classNames() }}</span> }
    </form>
    <h2 class="section">Bekleyenler</h2>
    <div class="stack">
      @for (a of open(); track a.id) {
        <a class="card item reveal" [routerLink]="['/odev', a.id]">
          <div class="row"><strong>{{ a.title }}</strong><span class="spacer"></span><span class="chip" [class.warn]="soon(a)">{{ due(a) }}</span></div>
          <p class="muted">{{ a.className }} · {{ a.itemsDone }} / {{ a.items }} içerik bitti</p>
          <div class="bar-track" role="progressbar" [attr.aria-valuenow]="share(a)" aria-valuemin="0" aria-valuemax="100" [attr.aria-label]="a.title + ' ilerlemesi'">
            <div class="bar-fill" [style.width.%]="share(a)"></div></div>
        </a>
      } @empty { <p class="card empty">Bekleyen ödevin yok.</p> }
    </div>
    @if (done().length) {
      <h2 class="section">Teslim ettiklerin</h2>
      <div class="stack">
        @for (a of done(); track a.id) {
          <a class="card item" [routerLink]="['/odev', a.id]">
            <div class="row"><strong>{{ a.title }}</strong><span class="spacer"></span>
              @if (a.needsGrading) { <span class="chip warn">Öğretmen değerlendiriyor</span> } @else { <span class="chip done">{{ percent(a.percent) }}</span> }
              @if (a.late) { <span class="chip warn">Geç teslim</span> }</div>
            <p class="muted">{{ a.className }}</p>
          </a>
        }
      </div>
    }`,
  changeDetection: ChangeDetectionStrategy.Eager,
  styles: [`.join{margin-bottom:8px}.code{max-width:220px}.code input{text-transform:uppercase;letter-spacing:2px}.section{margin-top:24px}
    .item{display:grid;gap:6px}`]
})
export class AssignmentsPage {
  private readonly api = inject(LearningApi);
  readonly list = signal<MyAssignmentRow[]>([]);
  readonly classes = signal<StudentClass[]>([]);
  readonly busy = signal(false);
  readonly error = signal('');
  readonly message = signal('');
  readonly percent = percentText;
  code = '';

  constructor() { this.load(); }

  open(): MyAssignmentRow[] { return this.list().filter(a => a.status === 'Assigned'); }
  done(): MyAssignmentRow[] { return this.list().filter(a => a.status !== 'Assigned'); }
  classNames(): string { return this.classes().map(c => c.name).join(', '); }
  share(a: MyAssignmentRow): number { return a.items ? Math.round(100 * a.itemsDone / a.items) : 0; }
  soon(a: MyAssignmentRow): boolean { return new Date(a.dueAt).getTime() - Date.now() < 24 * 3600 * 1000; }
  due(a: MyAssignmentRow): string {
    const date = new Date(a.dueAt);
    if (date.getTime() < Date.now()) return a.allowLate ? 'Süresi geçti, geç teslim edebilirsin' : 'Süresi geçti';
    return 'Son gün ' + date.toLocaleString('tr-TR', { dateStyle: 'medium', timeStyle: 'short' });
  }

  join(): void {
    this.busy.set(true); this.error.set(''); this.message.set('');
    this.api.joinClass(this.code.trim()).subscribe({
      next: c => { this.busy.set(false); this.code = ''; this.message.set(`"${c.name}" sınıfına katıldın.`); this.load(); },
      error: e => { this.busy.set(false); this.error.set(problem(e, 'Sınıfa katılınamadı.')); }
    });
  }

  private load(): void {
    forkJoin({ list: this.api.assignments(), classes: this.api.classes() }).subscribe({
      next: r => { this.list.set(r.list); this.classes.set(r.classes); },
      error: e => this.error.set(problem(e, 'Ödevlerin yüklenemedi.'))
    });
  }
}
