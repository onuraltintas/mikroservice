import { Component, DestroyRef, OnInit, computed, inject, signal, ChangeDetectionStrategy } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { STUDIO_STYLES, problemText } from './studio-ui';
import {
  AvailableItem, EditorLessonPage, EditorTopicRow, LearningLesson, PackageItemRequest, PackageRole, ROLE_NAMES, ROLE_TYPES, TYPE_NAMES,
  TopicPackage, TopicPackagesService, defaultRole
} from './topic-packages.service';

interface DraftItem extends PackageItemRequest { title: string; type: string; versionNo: number; latestVersionNo: number | null }

/**
 * ADR-004 L1.2 and L1.7: "Konu paketleri". The editor picks a lesson, sees which topics have content and a package, and builds a
 * topic's package from the published content of that topic, each item with its role on the topic page.
 */
@Component({
  selector: 'app-topic-packages', standalone: true, imports: [FormsModule, RouterLink],
  template: `<section class="studio" aria-labelledby="tp-title">
    <div class="row"><h2 id="tp-title">maxöğren konu paketleri</h2><span class="spacer"></span><a class="button" routerLink="/dashboard/icerik">İçerik Stüdyosu</a></div>
    <p class="muted">Öğrenci bir konuyu ancak yayımlanmış paketi varsa görür. Paket, konuya yerleştirilmiş yayımlanmış içeriklerden kurulur.</p>
    @if (error()) { <p role="alert">{{ error() }}</p> }
    @if (message()) { <p role="status" class="ok">{{ message() }}</p> }
    <div class="card row">
      <label class="grow">Ders<select name="lesson" [ngModel]="lessonId()" (ngModelChange)="openLesson($event)">
        <option [ngValue]="null">Ders seçin</option>
        @for (l of lessons(); track l.id) { <option [ngValue]="l.id">{{ lessonLabel(l) }}</option> }
      </select></label>
      <label class="check"><input type="checkbox" name="missing" [ngModel]="onlyMissing()" (ngModelChange)="onlyMissing.set($event)">Yalnız içeriği ya da paketi eksik konular</label>
    </div>
    @if (page(); as p) {
      <div class="card">
        <p class="muted">{{ p.topics.length }} konu · içeriği olmayan {{ p.topicsWithoutContent }} · yayımlanmış paketi olmayan {{ p.topicsWithoutPackage }}</p>
        <table><thead><tr><th scope="col">Ünite</th><th scope="col">Konu</th><th scope="col">İçerik</th><th scope="col">Paket</th><th scope="col"></th></tr></thead><tbody>
          @for (t of visibleTopics(); track t.topicId) {
            <tr [class.muted]="!t.isActive" [attr.aria-current]="t.topicId === topicId() ? 'true' : null">
              <td>{{ t.unitName }}</td><td>{{ t.name }}</td>
              <td>@if (countText(t); as c) { {{ c }} } @else { <span class="warn">İçerik yok</span> }</td>
              <td>@switch (t.packageStatus) { @case ('Published') { Yayında · {{ t.packageItems }} içerik } @case ('Draft') { Taslak · {{ t.packageItems }} içerik } @default { — } }</td>
              <td><button type="button" (click)="openTopic(t)" [disabled]="!countText(t) && !t.packageStatus">Düzenle</button></td>
            </tr>
          } @empty { <tr><td colspan="5">Bu seçimle konu yok.</td></tr> }
        </tbody></table>
      </div>
    }
    @if (topicId() && draft(); as items) {
      <form class="card studio" (ngSubmit)="save()" aria-labelledby="tp-topic">
        <div class="row"><h3 id="tp-topic">{{ topicName() }}</h3><span class="spacer"></span>
          @if (pkg(); as current) { <span class="muted">{{ current.status === 'Published' ? 'Yayında' : 'Taslak' }}</span> }</div>
        <table><thead><tr><th scope="col">Sıra</th><th scope="col">İçerik</th><th scope="col">Rol</th><th scope="col">Tamamlama için gerekli</th><th scope="col">Süre (dk)</th><th scope="col"></th></tr></thead><tbody>
          @for (item of items; track item.contentId; let i = $index; let last = $last) { <tr>
            <td class="num">{{ i + 1 }}
              <button type="button" (click)="move(i, -1)" [disabled]="i === 0" aria-label="Yukarı taşı">↑</button>
              <button type="button" (click)="move(i, 1)" [disabled]="last" aria-label="Aşağı taşı">↓</button></td>
            <td>{{ item.title }} <small>{{ typeName(item.type) }} · sürüm {{ item.versionNo }}</small>
              @if (item.latestVersionNo && item.latestVersionNo > item.versionNo) { <small class="warn"> · yeni sürüm {{ item.latestVersionNo }} var, kaydedince alınır</small> }</td>
            <td><select [name]="'r' + i" [(ngModel)]="item.role" aria-label="Rol">
              @for (role of rolesFor(item.type); track role) { <option [ngValue]="role">{{ roleName(role) }}</option> }</select></td>
            <td><input type="checkbox" [name]="'q' + i" [(ngModel)]="item.requiredForCompletion" aria-label="Tamamlama için gerekli"></td>
            <td><input type="number" min="1" max="600" [name]="'m' + i" [(ngModel)]="item.estimatedMinutes" aria-label="Tahmini süre"></td>
            <td><button type="button" (click)="remove(i)" aria-label="Paketten çıkar">✕</button></td></tr>
          } @empty { <tr><td colspan="6">Paket boş. Aşağıdan içerik ekleyin.</td></tr> }
        </tbody></table>
        <h4>Bu konudaki yayımlanmış içerikler</h4>
        <ul class="plain">
          @for (a of unused(); track a.contentId) {
            <li><button type="button" (click)="add(a)" [disabled]="!defaultRoleFor(a.type)">Ekle</button> {{ a.title }} <small>{{ typeName(a.type) }}</small></li>
          } @empty { <li class="muted">Eklenmemiş içerik yok. İçerik Stüdyosu'nda bu konuya içerik yerleştirip yayımlayın.</li> }
        </ul>
        <div class="row"><span class="spacer"></span>
          <button type="button" (click)="closeTopic()">Kapat</button>
          @if (pkg()?.status === 'Published') { <button type="button" (click)="unpublish()" [disabled]="busy()">Yayından kaldır</button> }
          <button type="submit" [disabled]="busy()">Kaydet</button>
          @if (pkg(); as current) { @if (current.status !== 'Published') { <button type="button" class="primary" (click)="publish()" [disabled]="busy() || dirty() || !current.items.length">Yayımla</button> } }
        </div>
        @if (dirty()) { <p class="muted">Değişiklikleri kaydedin; yayım kaydedilmiş paketle yapılır.</p> }
      </form>
    }
  </section>`,
  changeDetection: ChangeDetectionStrategy.Eager,
  styles: [STUDIO_STYLES + `.grow{flex:1;min-width:14rem}.warn{color:var(--ui-danger,#b42318)}.plain{list-style:none;padding:0;display:grid;gap:.35rem}
    tr[aria-current]{outline:2px solid var(--ui-brand,#4f46e5)}td input[type=number]{width:5rem}`]
})
export class TopicPackagesPage implements OnInit {
  private readonly api = inject(TopicPackagesService);
  private readonly destroy = inject(DestroyRef);
  readonly lessons = signal<LearningLesson[]>([]);
  readonly lessonId = signal<string | null>(null);
  readonly page = signal<EditorLessonPage | null>(null);
  readonly onlyMissing = signal(false);
  readonly topicId = signal<string | null>(null);
  readonly topicName = signal('');
  readonly pkg = signal<TopicPackage | null>(null);
  readonly available = signal<AvailableItem[]>([]);
  readonly draft = signal<DraftItem[] | null>(null);
  readonly dirty = signal(false);
  readonly busy = signal(false);
  readonly error = signal('');
  readonly message = signal('');

  readonly visibleTopics = computed(() => (this.page()?.topics ?? [])
    .filter(t => !this.onlyMissing() || !this.countText(t) || t.packageStatus !== 'Published'));
  readonly unused = computed(() => {
    const taken = new Set((this.draft() ?? []).map(item => item.contentId));
    return this.available().filter(a => !taken.has(a.contentId));
  });

  ngOnInit(): void {
    this.api.lessons().pipe(takeUntilDestroyed(this.destroy)).subscribe({
      next: lessons => this.lessons.set(lessons),
      error: e => this.error.set(problemText(e, 'Dersler yüklenemedi.'))
    });
  }

  lessonLabel(l: LearningLesson): string {
    return [l.examCode, l.grade ? `${l.grade}. sınıf` : null, l.name].filter(Boolean).join(' · ');
  }
  roleName(role: PackageRole): string { return ROLE_NAMES[role]; }
  typeName(type: string): string { return TYPE_NAMES[type] ?? type; }
  rolesFor(type: string): PackageRole[] { return (Object.keys(ROLE_TYPES) as PackageRole[]).filter(role => ROLE_TYPES[role].includes(type)); }
  defaultRoleFor(type: string): PackageRole | null { return defaultRole(type); }

  countText(t: EditorTopicRow): string {
    return Object.entries(t.contentCounts).map(([type, n]) => `${n} ${this.typeName(type).toLocaleLowerCase('tr')}`).join(', ');
  }

  openLesson(id: string | null): void {
    this.lessonId.set(id);
    this.closeTopic();
    this.page.set(null);
    if (!id) return;
    this.api.lesson(id).pipe(takeUntilDestroyed(this.destroy)).subscribe({
      next: page => this.page.set(page),
      error: e => this.error.set(problemText(e, 'Dersin konuları yüklenemedi.'))
    });
  }

  openTopic(t: EditorTopicRow): void {
    this.error.set(''); this.message.set('');
    this.topicId.set(t.topicId);
    this.topicName.set(t.name);
    this.api.topic(t.topicId).pipe(takeUntilDestroyed(this.destroy)).subscribe({
      next: page => this.load(page.package, page.available),
      error: e => this.error.set(problemText(e, 'Konu paketi yüklenemedi.'))
    });
  }

  closeTopic(): void { this.topicId.set(null); this.draft.set(null); this.pkg.set(null); this.dirty.set(false); }

  add(a: AvailableItem): void {
    const role = defaultRole(a.type);
    if (!role) return;
    this.draft.update(items => [...(items ?? []), { contentId: a.contentId, role, requiredForCompletion: false,
      estimatedMinutes: a.estimatedSeconds ? Math.max(1, Math.round(a.estimatedSeconds / 60)) : null, title: a.title, type: a.type,
      versionNo: a.versionNo, latestVersionNo: a.versionNo }]);
    this.dirty.set(true);
  }

  remove(i: number): void { this.draft.update(items => (items ?? []).filter((_, j) => j !== i)); this.dirty.set(true); }

  move(i: number, step: number): void {
    this.draft.update(items => {
      const list = [...(items ?? [])];
      const [item] = list.splice(i, 1);
      list.splice(i + step, 0, item);
      return list;
    });
    this.dirty.set(true);
  }

  save(): void {
    const topicId = this.topicId(); const lessonId = this.lessonId(); const items = this.draft();
    if (!topicId || !lessonId || !items) return;
    this.run(this.api.save(topicId, lessonId, this.pkg()?.revision ?? null, items.map(({ contentId, role, requiredForCompletion, estimatedMinutes }) =>
      ({ contentId, role, requiredForCompletion, estimatedMinutes: estimatedMinutes || null }))), 'Paket kaydedildi.');
  }

  publish(): void {
    const topicId = this.topicId(); const current = this.pkg();
    if (topicId && current) this.run(this.api.publish(topicId, current.revision), 'Paket yayımlandı; öğrenciler bu konuyu görebilir.');
  }

  unpublish(): void {
    const topicId = this.topicId(); const current = this.pkg();
    if (topicId && current) this.run(this.api.unpublish(topicId, current.revision), 'Paket yayından kaldırıldı.');
  }

  private run(call: ReturnType<TopicPackagesService['save']>, done: string): void {
    this.busy.set(true); this.error.set(''); this.message.set('');
    call.pipe(takeUntilDestroyed(this.destroy)).subscribe({
      next: saved => {
        this.busy.set(false);
        this.load(saved, this.available());
        this.message.set(done);
        const lesson = this.lessonId();
        if (lesson) this.api.lesson(lesson).pipe(takeUntilDestroyed(this.destroy)).subscribe({ next: page => this.page.set(page) });
      },
      error: e => { this.busy.set(false); this.error.set(problemText(e)); }
    });
  }

  private load(pkg: TopicPackage | null, available: AvailableItem[]): void {
    this.pkg.set(pkg);
    this.available.set(available);
    const latest = new Map(available.map(a => [a.contentId, a.versionNo]));
    this.draft.set((pkg?.items ?? []).map(item => ({ contentId: item.contentId, role: item.role, requiredForCompletion: item.requiredForCompletion,
      estimatedMinutes: item.estimatedMinutes, title: item.title, type: item.contentType, versionNo: item.versionNo,
      latestVersionNo: latest.get(item.contentId) ?? null })));
    this.dirty.set(false);
  }
}
