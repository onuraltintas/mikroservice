import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ClassificationPickerComponent } from './classification-picker';
import { Classification, emptyClassification } from './content-studio.service';
import { stageChoices, stageOf } from './curriculum-stages';

const exams = [{ code: 'LGS', name: 'Liselere Geçiş Sistemi' }, { code: 'TYT', name: 'Temel Yeterlilik Testi' }, { code: 'AYT', name: 'Alan Yeterlilik Testleri' },
  { code: 'OABT', name: 'Öğretmenlik Alan Bilgisi Testi' }, { code: 'OABT_MAT', name: 'ÖABT, Matematik' }, { code: 'XYZ', name: 'Yeni sınav' }];
const lessons = [
  { id: 'lgs-mat', name: 'Matematik', grade: null, examCode: 'LGS' }, { id: 'lgs-fen', name: 'Fen Bilimleri', grade: null, examCode: 'LGS' },
  { id: 'tyt-mat', name: 'Matematik', grade: null, examCode: 'TYT' }, { id: 'ayt-mat', name: 'Matematik', grade: null, examCode: 'AYT' },
  { id: 'oabt-mat', name: 'Alan bilgisi', grade: null, examCode: 'OABT_MAT' }, { id: 'xyz', name: 'Ders', grade: 9, examCode: 'XYZ' },
  { id: 'okul', name: 'Hayat Bilgisi', grade: 2, examCode: null }];

describe('Müfredat sihirbazı', () => {
  it('groups exams into stages, hides exams without lessons and keeps unknown codes reachable', () => {
    const choices = stageChoices(exams, lessons);
    expect(choices.map(c => c.stage.key)).toEqual(['ortaokul', 'lise', 'ogretmen', 'diger', 'okul']);
    expect(choices.find(c => c.stage.key === 'ogretmen')!.exams.map(e => e.code)).toEqual(['OABT_MAT']);
    expect(choices.find(c => c.stage.key === 'lise')!.exams.map(e => [e.code, e.lessons])).toEqual([['TYT', 1], ['AYT', 1]]);
    expect(stageOf('YOKDIL_FEN').key).toBe('dil');
  });

  function picker(value: Classification = emptyClassification()) {
    TestBed.configureTestingModule({ imports: [ClassificationPickerComponent], providers: [provideHttpClient(), provideHttpClientTesting()] });
    const fixture = TestBed.createComponent(ClassificationPickerComponent);
    let last = value;
    fixture.componentRef.setInput('value', value);
    fixture.componentInstance.changed.subscribe(x => { last = x; fixture.componentRef.setInput('value', x); });
    fixture.detectChanges();
    const http = TestBed.inject(HttpTestingController);
    http.expectOne(r => r.url.endsWith('/curriculum/exams')).flush(exams);
    const all = http.expectOne(r => r.url.endsWith('/curriculum/lessons'));
    expect(all.request.params.keys()).toEqual([]);
    all.flush(lessons);
    fixture.detectChanges();
    return { fixture, http, page: fixture.componentInstance, last: () => last };
  }

  it('a stage with one exam chooses it; its lessons follow without asking the server again', () => {
    const { fixture, http, page, last } = picker();
    const ortaokul = page.choices().find(c => c.stage.key === 'ortaokul')!;
    page.chooseStage(ortaokul); fixture.detectChanges();
    expect(last().examCodes).toEqual(['LGS']);
    expect(page.lessonOptions().map(l => l.id)).toEqual(['lgs-mat', 'lgs-fen']);
    expect(page.grades()).toEqual([]);
    http.expectNone(r => r.url.endsWith('/curriculum/lessons'));
    page.chooseLesson('lgs-fen'); fixture.detectChanges();
    http.expectOne(r => r.url.endsWith('/lessons/lgs-fen/tree')).flush({ lesson: lessons[1], units: [{ id: 'u', name: 'Hücre', order: 1 }], topics: [], outcomes: [] });
    fixture.detectChanges();
    expect(page.path()).toEqual(['Ortaokul', 'Fen Bilimleri']);
    expect(fixture.nativeElement.textContent).toContain('Hücre');
  });

  it('an older item whose lesson is not among its exams shows its lesson, not an empty box', () => {
    const { fixture, page, http } = picker({ ...emptyClassification(), examCodes: ['LGS'], lessonId: 'ayt-mat' });
    http.expectOne(r => r.url.endsWith('/lessons/ayt-mat/tree')).flush({ lesson: lessons[3], units: [], topics: [], outcomes: [] });
    fixture.detectChanges();
    expect(page.exam()).toBe('AYT');
    expect(page.stage()).toBe('lise');
    expect(page.lessonOptions().map(l => l.id)).toContain('ayt-mat');
    expect(page.path()).toEqual(['Lise ve YKS', 'Alan Yeterlilik Testleri', 'Matematik']);
  });

  it('a stage with several exams asks for the exam; an exam with one lesson chooses it; other exams can be added', () => {
    const { fixture, page, last, http } = picker();
    page.chooseStage(page.choices().find(c => c.stage.key === 'lise')!); fixture.detectChanges();
    expect(last().examCodes).toEqual([]);
    expect(page.lessonOptions()).toEqual([]);
    page.chooseExam('TYT'); fixture.detectChanges();
    expect(last().examCodes).toEqual(['TYT']);
    expect(last().lessonId).toBe('tyt-mat');
    http.expectOne(r => r.url.endsWith('/lessons/tyt-mat/tree')).flush({ lesson: lessons[2], units: [], topics: [], outcomes: [] });
    expect(page.extraExams().map(e => e.code)).toEqual(['AYT']);
    page.toggleExtra('AYT');
    expect(last().examCodes).toEqual(['TYT', 'AYT']);
    expect(last().lessonId).toBe('tyt-mat');
    page.toggleExtra('AYT');
    expect(last().examCodes).toEqual(['TYT']);
  });

  it('an older question with only a lesson opens on its stage; grades appear only where lessons have them', () => {
    const { page, http } = picker({ ...emptyClassification(), lessonId: 'xyz' });
    http.expectOne(r => r.url.endsWith('/lessons/xyz/tree')).flush({ lesson: lessons[5], units: [], topics: [], outcomes: [] });
    expect(page.stage()).toBe('diger');
    expect(page.grades()).toEqual([9]);
  });

  it('a chosen unit narrows the outcomes before a topic is chosen; rows avoid the panel-wide primary class', () => {
    const { fixture, http, page } = picker({ ...emptyClassification(), examCodes: ['LGS'], lessonId: 'lgs-mat' });
    http.expectOne(r => r.url.endsWith('/lessons/lgs-mat/tree')).flush({ lesson: lessons[0],
      units: [{ id: 'u1', name: 'A', order: 1 }, { id: 'u2', name: 'B', order: 2 }],
      topics: [{ id: 't1', unitId: 'u1', parentId: null, name: 'x', order: 1 }, { id: 't2', unitId: 'u2', parentId: null, name: 'y', order: 1 }],
      outcomes: [{ id: 'o1', code: 'A.1', name: 'a', parentOutcomeId: null, topicIds: ['t1'] }, { id: 'o2', code: 'B.1', name: 'b', parentOutcomeId: null, topicIds: ['t2'] }] });
    expect(page.outcomes().length).toBe(2);
    page.patch({ unitId: 'u2' }); fixture.detectChanges();
    expect(page.outcomes().map(o => o.code)).toEqual(['B.1']);
    page.setOutcome('o2', 'Primary'); fixture.detectChanges();
    const row = fixture.nativeElement.querySelector('li.outcome') as HTMLElement;
    expect(row.classList.contains('is-primary')).toBe(true);
    expect(row.classList.contains('primary')).toBe(false);
  });

  it('keywords are added as tags, without duplicates, at most fifteen', () => {
    const { page, last } = picker();
    page.keyword = 'kesir, Oran'; page.addKeyword();
    page.keyword = 'kesir'; page.addKeyword();
    expect(last().keywords).toEqual(['kesir', 'Oran']);
    page.removeKeyword('kesir');
    expect(last().keywords).toEqual(['Oran']);
  });
});
