import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { provideRouter } from '@angular/router';
import { AssessmentEditorComponent, FormBody, newFormBody } from './assessment-editor';
import { ContentTemplatesPage } from './content-templates.page';
import { answerText } from './content-print.page';

const template = { id: 't1', code: 'lgs-sayisal', name: 'LGS sayısal', examCode: 'LGS', timeLimitMinutes: 80, wrongPenalty: 1 / 3, isActive: true,
  questionCount: 3, createdAt: '', updatedAt: null, sections: [{ title: 'Matematik', lessonId: 'mat', questionCount: 2 }, { title: 'Fen', lessonId: 'fen', questionCount: 1 }] };

describe('İçerik Stüdyosu testler', () => {
  function editor(value: FormBody = newFormBody()) {
    TestBed.configureTestingModule({ imports: [AssessmentEditorComponent], providers: [provideHttpClient(), provideHttpClientTesting()] });
    const fixture = TestBed.createComponent(AssessmentEditorComponent);
    fixture.componentRef.setInput('value', value);
    let last = value;
    fixture.componentInstance.changed.subscribe(x => { last = x; fixture.componentRef.setInput('value', x); });
    fixture.detectChanges();
    const http = TestBed.inject(HttpTestingController);
    http.expectOne(r => r.url.endsWith('/content/v1/templates')).flush([template]);
    http.expectOne(r => r.url.endsWith('/curriculum/lessons')).flush([]);
    return { fixture, http, page: fixture.componentInstance, last: () => last };
  }

  it('a template sets the sections, time and penalty, then fills them from the pool without repeating a question', () => {
    const { http, page, last } = editor();
    page.applyTemplate('t1');
    expect(last().sections.map(s => [s.title, s.lessonId])).toEqual([['Matematik', 'mat'], ['Fen', 'fen']]);
    expect(last().timeLimitMinutes).toBe(80);
    expect(last().settings?.wrongPenalty).toBeCloseTo(1 / 3);
    page.fillAll();
    const pick = http.expectOne(r => r.url.endsWith('/assemblies/pick'));
    expect(pick.request.body.sections).toEqual([{ key: 's1', lessonId: 'mat', count: 2 }, { key: 's2', lessonId: 'fen', count: 1 }]);
    pick.flush({ seed: 1, sections: [
      { key: 's1', requested: 2, shortage: 1, notes: [], items: [{ contentId: 'q1', versionNo: 2, title: 'Kesirler', difficulty: 2, topicId: null, primaryOutcomeId: null, stimulusId: null }] },
      { key: 's2', requested: 1, shortage: 0, notes: [], items: [{ contentId: 'q2', versionNo: 1, title: 'Hücre', difficulty: 3, topicId: null, primaryOutcomeId: null, stimulusId: 'st' }] }] });
    expect(last().sections[0].items).toEqual([{ contentId: 'q1', versionNo: 2 }]);
    expect(page.titles()['q2']).toBe('Hücre');
    expect(page.notes().join(' ')).toContain('1 soru eksik');
    expect(page.notes().join(' ')).toContain('ortak metne bağlı');
    expect(page.pickCount['s1']).toBe(2);
    page.pickCount['s1'] = 0;
    page.fill(0);
    expect(page.error()).toContain('kaç soru');
    page.pickCount['s1'] = 1;
    page.fill(0);
    expect(http.expectOne(r => r.url.endsWith('/assemblies/pick')).request.body.excludeIds).toEqual(['q1', 'q2']);
  });

  it('adds a searched question once and numbers questions across sections', () => {
    const { page, last } = editor({ ...newFormBody(), sections: [{ id: 's1', title: 'A', lessonId: 'mat', items: [{ contentId: 'q1', versionNo: 1 }] },
      { id: 's2', title: 'B', lessonId: 'mat', items: [] }] });
    const row = { id: 'q9', title: 'Yeni', publishedVersionNo: 3, isRetired: false } as never;
    page.add(1, row); page.add(0, row);
    expect(last().sections[1].items).toEqual([{ contentId: 'q9', versionNo: 3 }]);
    expect(last().sections[0].items.length).toBe(1);
    expect(page.number(1, 0)).toBe(2);
  });

  it('writes the answer key from the questions', () => {
    expect(answerText({ parts: [{ interaction: { type: 'single', correct: 'C' } }] })).toBe('C');
    expect(answerText({ parts: [{ interaction: { type: 'trueFalse', correct: false } }, { interaction: { type: 'numeric', answer: 12 } }] })).toBe('Y · 12');
    expect(answerText({ parts: [{ interaction: { type: 'essay' } }] })).toBe('—');
  });

  it('a ready exam distribution fills the template and matches lessons by name', () => {
    TestBed.configureTestingModule({ imports: [ContentTemplatesPage], providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter([])] });
    const fixture = TestBed.createComponent(ContentTemplatesPage); fixture.detectChanges();
    const http = TestBed.inject(HttpTestingController);
    http.expectOne(r => r.url.endsWith('/templates')).flush([]);
    http.expectOne(r => r.url.endsWith('/curriculum/exams')).flush([{ code: 'LGS', name: 'LGS' }]);
    const page = fixture.componentInstance;
    page.edit(null);
    http.expectOne(r => r.url.endsWith('/curriculum/lessons')).flush([]);
    page.usePreset(page.presets[1].request);
    const lessons = http.expectOne(r => r.url.endsWith('/curriculum/lessons'));
    expect(lessons.request.params.get('exam')).toBe('LGS');
    lessons.flush([{ id: 'mat', name: 'Matematik', grade: 8, examCode: 'LGS' }, { id: 'fen', name: 'Fen Bilimleri', grade: 8, examCode: 'LGS' }]);
    expect(page.draft()!.sections.map(s => s.lessonId)).toEqual(['mat', 'fen']);
    expect(page.draft()!.timeLimitMinutes).toBe(80);
    page.save();
    const create = http.expectOne(r => r.method === 'POST' && r.url.endsWith('/templates'));
    expect(create.request.body.code).toBe('lgs-sayisal');
    expect(create.request.body.id).toBeUndefined();
  });
});
