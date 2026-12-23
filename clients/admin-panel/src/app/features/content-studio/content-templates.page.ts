import { Component, DestroyRef, OnInit, inject, signal, ChangeDetectionStrategy } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { AssessmentTemplate, ContentStudioService, ExamOption, LessonOption, TemplateRequest } from './content-studio.service';
import { STUDIO_STYLES, problemText } from './studio-ui';

/** Ready section lists of the national exams (ÖSYM / MEB 2026); the admin still chooses each section's lesson. */
export const TEMPLATE_PRESETS: { label: string; request: Omit<TemplateRequest, 'sections'> & { sections: { title: string; questionCount: number }[] } }[] = [
  { label: 'LGS sözel', request: { code: 'lgs-sozel', name: 'LGS sözel bölüm', examCode: 'LGS', timeLimitMinutes: 75, wrongPenalty: 1 / 3, isActive: true,
    sections: [{ title: 'Türkçe', questionCount: 20 }, { title: 'T.C. İnkılap Tarihi ve Atatürkçülük', questionCount: 10 },
      { title: 'Din Kültürü ve Ahlak Bilgisi', questionCount: 10 }, { title: 'Yabancı Dil', questionCount: 10 }] } },
  { label: 'LGS sayısal', request: { code: 'lgs-sayisal', name: 'LGS sayısal bölüm', examCode: 'LGS', timeLimitMinutes: 80, wrongPenalty: 1 / 3, isActive: true,
    sections: [{ title: 'Matematik', questionCount: 20 }, { title: 'Fen Bilimleri', questionCount: 20 }] } },
  { label: 'TYT', request: { code: 'tyt', name: 'TYT denemesi', examCode: 'TYT', timeLimitMinutes: 165, wrongPenalty: 0.25, isActive: true,
    sections: [{ title: 'Türkçe', questionCount: 40 }, { title: 'Sosyal Bilimler', questionCount: 20 }, { title: 'Temel Matematik', questionCount: 40 },
      { title: 'Fen Bilimleri', questionCount: 20 }] } },
  { label: 'AYT', request: { code: 'ayt', name: 'AYT denemesi', examCode: 'AYT', timeLimitMinutes: 180, wrongPenalty: 0.25, isActive: true,
    sections: [{ title: 'Türk Dili ve Edebiyatı-Sosyal Bilimler-1', questionCount: 40 }, { title: 'Sosyal Bilimler-2', questionCount: 40 },
      { title: 'Matematik', questionCount: 40 }, { title: 'Fen Bilimleri', questionCount: 40 }] } }
];

type Draft = TemplateRequest & { id: string | null };

/** ADR-002 F2: test and mock-exam templates (deneme şablonları), kept by the content admin. */
@Component({
  selector: 'app-content-templates', standalone: true, imports: [FormsModule, RouterLink],
  template: `<section class="studio" aria-labelledby="tpl-title">
    <div class="row"><h2 id="tpl-title">Test ve deneme şablonları</h2><span class="spacer"></span><a class="button" routerLink="/dashboard/icerik">İçerik Stüdyosu</a>
      <button type="button" class="primary" (click)="edit(null)">Yeni şablon</button></div>
    @if (error()) { <p role="alert">{{ error() }}</p> }
    @if (message()) { <p role="status" class="ok">{{ message() }}</p> }
    <div class="card"><table><thead><tr><th scope="col">Şablon</th><th scope="col">Sınav</th><th scope="col">Soru</th><th scope="col">Süre</th><th scope="col">Yanlış cezası</th><th scope="col"></th></tr></thead><tbody>
      @for (t of templates(); track t.id) { <tr [class.muted]="!t.isActive"><td>{{ t.name }} <small>{{ t.code }}</small>@if (!t.isActive) { <small> · pasif</small> }</td>
        <td>{{ t.examCode ?? '—' }}</td><td class="num">{{ t.questionCount }}</td><td class="num">{{ t.timeLimitMinutes ? t.timeLimitMinutes + ' dk' : '—' }}</td>
        <td>{{ penaltyText(t.wrongPenalty) }}</td><td><button type="button" (click)="edit(t)">Düzenle</button></td></tr> }
      @empty { <tr><td colspan="6">Henüz şablon yok. "Yeni şablon" ile hazır LGS, TYT, AYT dağılımlarından başlayabilirsiniz.</td></tr> }
    </tbody></table></div>
    @if (draft(); as d) {
      <form class="card studio" (ngSubmit)="save()">
        <div class="row"><h3>{{ d.id ? 'Şablonu düzenle' : 'Yeni şablon' }}</h3><span class="spacer"></span>
          @if (!d.id) { <span class="muted">Hazır dağılım:</span> @for (p of presets; track p.label) { <button type="button" (click)="usePreset(p.request)">{{ p.label }}</button> } }</div>
        <div class="row">
          <label>Kod<input name="code" required [disabled]="!!d.id" [(ngModel)]="d.code" placeholder="lgs-sayisal"></label>
          <label class="grow">Ad<input name="name" required maxlength="120" [(ngModel)]="d.name"></label>
          <label>Sınav<select name="exam" [(ngModel)]="d.examCode" (ngModelChange)="loadLessons()"><option [ngValue]="null">Yok</option>
            @for (e of exams(); track e.code) { <option [ngValue]="e.code">{{ e.name }}</option> }</select></label>
          <label>Süre (dk)<input name="time" type="number" min="1" max="600" [(ngModel)]="d.timeLimitMinutes"></label>
          <label>Yanlış cezası<select name="penalty" [(ngModel)]="d.wrongPenalty">
            <option [ngValue]="0">Yok</option><option [ngValue]="0.25">4 yanlış 1 doğruyu götürür</option><option [ngValue]="penaltyThird">3 yanlış 1 doğruyu götürür</option></select></label>
          <label class="check"><input type="checkbox" name="active" [(ngModel)]="d.isActive">Kullanımda</label>
        </div>
        <table><thead><tr><th scope="col">Bölüm</th><th scope="col">Ders</th><th scope="col">Soru</th><th scope="col">Süre (dk)</th><th scope="col"></th></tr></thead><tbody>
          @for (s of d.sections; track $index; let i = $index) { <tr>
            <td><input [name]="'t' + i" required maxlength="80" [(ngModel)]="s.title" aria-label="Bölüm adı"></td>
            <td><select [name]="'l' + i" required [(ngModel)]="s.lessonId" aria-label="Ders"><option [ngValue]="''">Ders seçin</option>
              @for (l of lessons(); track l.id) { <option [ngValue]="l.id">{{ l.name }}{{ l.grade ? ' · ' + l.grade + '. sınıf' : '' }}</option> }</select></td>
            <td><input [name]="'c' + i" type="number" min="1" max="300" required [(ngModel)]="s.questionCount" aria-label="Soru sayısı"></td>
            <td><input [name]="'m' + i" type="number" min="1" max="600" [(ngModel)]="s.timeLimitMinutes" aria-label="Bölüm süresi"></td>
            <td><button type="button" (click)="d.sections.splice(i, 1)" [disabled]="d.sections.length <= 1" aria-label="Bölümü kaldır">✕</button></td></tr> }
        </tbody></table>
        <div class="row"><button type="button" (click)="d.sections.push({ title: '', lessonId: '', questionCount: 10 })">Bölüm ekle</button>
          <span class="muted">Toplam {{ total(d) }} soru</span><span class="spacer"></span>
          <button type="button" (click)="draft.set(null)">Vazgeç</button><button type="submit" class="primary" [disabled]="busy()">Kaydet</button></div>
      </form>
    }
  </section>`,
  changeDetection: ChangeDetectionStrategy.Eager,
  styles: [STUDIO_STYLES + `.grow{flex:1;min-width:14rem}td input,td select{width:100%}`]
})
export class ContentTemplatesPage implements OnInit {
  private readonly studio = inject(ContentStudioService);
  private readonly destroy = inject(DestroyRef);
  readonly templates = signal<AssessmentTemplate[]>([]);
  readonly exams = signal<ExamOption[]>([]);
  readonly lessons = signal<LessonOption[]>([]);
  readonly draft = signal<Draft | null>(null);
  readonly busy = signal(false);
  readonly error = signal('');
  readonly message = signal('');
  readonly presets = TEMPLATE_PRESETS;
  readonly penaltyThird = 1 / 3;

  ngOnInit() {
    this.load();
    this.studio.exams().pipe(takeUntilDestroyed(this.destroy)).subscribe({ next: x => this.exams.set(x), error: () => undefined });
  }

  penaltyText(p: number) { return p === 0 ? 'Yok' : Math.abs(p - 0.25) < 0.001 ? '4 yanlış 1 doğru' : Math.abs(p - 1 / 3) < 0.001 ? '3 yanlış 1 doğru' : String(p); }
  total(d: Draft) { return d.sections.reduce((sum, s) => sum + (+s.questionCount || 0), 0); }

  edit(t: AssessmentTemplate | null) {
    this.message.set(''); this.error.set('');
    this.draft.set(t ? { id: t.id, code: t.code, name: t.name, examCode: t.examCode, timeLimitMinutes: t.timeLimitMinutes,
      wrongPenalty: Math.abs(t.wrongPenalty - 1 / 3) < 0.001 ? this.penaltyThird : t.wrongPenalty, isActive: t.isActive, sections: t.sections.map(s => ({ ...s })) }
      : { id: null, code: '', name: '', examCode: null, timeLimitMinutes: null, wrongPenalty: 0.25, isActive: true, sections: [{ title: '', lessonId: '', questionCount: 10 }] });
    this.loadLessons();
  }

  /** A ready distribution: titles and counts; a lesson whose name matches the title is chosen too. */
  usePreset(preset: (typeof TEMPLATE_PRESETS)[number]['request']) {
    const d = this.draft(); if (!d) return;
    const exam = this.exams().find(e => e.code.toUpperCase() === preset.examCode)?.code ?? preset.examCode;
    this.draft.set({ ...d, ...preset, examCode: exam, id: null, sections: preset.sections.map(s => ({ ...s, lessonId: '' })) });
    this.loadLessons(true);
  }

  loadLessons(match = false) {
    const exam = this.draft()?.examCode ?? null;
    this.studio.lessons(exam, null).pipe(takeUntilDestroyed(this.destroy)).subscribe({
      next: lessons => {
        this.lessons.set(lessons);
        const d = this.draft();
        if (match && d) {
          const norm = (s: string) => s.toLocaleLowerCase('tr').replace(/[^a-zçğıöşü0-9]/g, '');
          d.sections.forEach(s => { s.lessonId ||= lessons.find(l => norm(l.name) === norm(s.title))?.id ?? ''; });
          this.draft.set({ ...d });
        }
      },
      error: () => this.error.set('Müfredat okunamadı; dersler listelenemiyor.')
    });
  }

  save() {
    const d = this.draft(); if (!d) return;
    const { id, ...body } = d;
    this.busy.set(true); this.error.set('');
    (id ? this.studio.updateTemplate(id, body) : this.studio.createTemplate(body)).pipe(takeUntilDestroyed(this.destroy)).subscribe({
      next: () => { this.busy.set(false); this.draft.set(null); this.message.set('Şablon kaydedildi.'); this.load(); },
      error: e => { this.busy.set(false); this.error.set(problemText(e)); }
    });
  }

  private load() {
    this.studio.templates(true).pipe(takeUntilDestroyed(this.destroy)).subscribe({ next: x => this.templates.set(x), error: e => this.error.set(problemText(e)) });
  }
}
