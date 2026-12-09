import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { MediaBody, MediaEditorComponent, clock, toSeconds } from './media-editor';
import { LessonBody, LessonEditorComponent } from './lesson-editor';
import { AuthService } from '../../core/auth/auth.service';

describe('İçerik Stüdyosu medya ve ders sayfası', () => {
  it('reads and writes chapter times', () => {
    expect([toSeconds('1:05'), toSeconds('1:00:00'), toSeconds('x')]).toEqual([65, 3600, null]);
    expect([clock(65), clock(3725)]).toEqual(['1:05', '1:02:05']);
  });

  function media(value: MediaBody) {
    TestBed.configureTestingModule({ imports: [MediaEditorComponent], providers: [provideHttpClient(), provideHttpClientTesting(), { provide: AuthService, useValue: { getToken: () => 't' } }] });
    const fixture = TestBed.createComponent(MediaEditorComponent);
    fixture.componentRef.setInput('kind', 'Video'); fixture.componentRef.setInput('libraryId', 'lib'); fixture.componentRef.setInput('value', value);
    let last = value;
    fixture.componentInstance.changed.subscribe(x => { last = x; fixture.componentRef.setInput('value', x); });
    fixture.detectChanges();
    return { fixture, page: fixture.componentInstance, http: TestBed.inject(HttpTestingController), last: () => last };
  }

  it('watches a video until the worker has made it and keeps chapters in time order', () => {
    const { fixture, page, http, last } = media({ assetId: 'v1' });
    http.expectOne(r => r.url.endsWith('/assets/v1/media-job')).flush({ assetId: 'v1', status: 'Failed', attempts: 3, error: 'bozuk', durationSeconds: null,
      renditions: [], createdAt: '', finishedAt: null, hlsUrl: null });
    fixture.detectChanges();
    expect(fixture.nativeElement.textContent).toContain('Video işlenemedi: bozuk');
    page.retry();
    http.expectOne(r => r.method === 'POST' && r.url.endsWith('/media-job/retry')).flush({ assetId: 'v1', status: 'Queued', attempts: 0, error: null,
      durationSeconds: null, renditions: [], createdAt: '', finishedAt: null, hlsUrl: null });
    http.expectOne(r => r.url.endsWith('/assets/v1/media-job'));
    page.addChapter(); page.setChapter(0, { title: 'Giriş' }); page.addChapter();
    page.setChapterTime(1, '2:00'); page.setChapterTime(0, '3:00');
    expect(last().chapters).toEqual([{ at: 120, title: '' }, { at: 180, title: 'Giriş' }]);
    page.setChapterTime(0, 'abc');
    expect(page.error()).toContain('dk:sn');
  });

  it('builds a lesson page from text and published content', () => {
    TestBed.configureTestingModule({ imports: [LessonEditorComponent], providers: [provideHttpClient(), provideHttpClientTesting()] });
    const fixture = TestBed.createComponent(LessonEditorComponent);
    let last: LessonBody = { blocks: [] };
    fixture.componentRef.setInput('value', last);
    fixture.componentInstance.changed.subscribe(x => { last = x; fixture.componentRef.setInput('value', x); });
    fixture.detectChanges();
    const page = fixture.componentInstance;
    page.addText();
    page.addContent({ id: 'v9', title: 'Kesir videosu', publishedVersionNo: 2 } as never);
    page.move(1, -1);
    expect(last.blocks.map(b => b.type)).toEqual(['content', 'text']);
    expect(last.blocks[0]).toEqual({ id: 'b2', type: 'content', contentId: 'v9', versionNo: 2 });
    expect(page.titles()['v9']).toBe('Kesir videosu');
    page.search();
    const search = TestBed.inject(HttpTestingController).expectOne(r => r.url.endsWith('/content/v1/items'));
    expect([search.request.params.get('type'), search.request.params.get('status')]).toEqual(['Video', 'Published']);
  });
});

import { GameEditorComponent, newGameBody, seeded, wordGrid } from './game-editor';

describe('İçerik Stüdyosu oyunlar', () => {
  it('hides every word that fits, the same way for the same seed', () => {
    const a = wordGrid(['kesir', 'payda', 'pay'], 10, 7);
    expect(a.missed).toEqual([]);
    expect(a.placed.map(p => p.word).sort()).toEqual(['KESİR', 'PAY', 'PAYDA']);
    for (const p of a.placed) expect(p.cells.map(([r, c]) => a.grid[r][c]).join('')).toBe(p.word);
    expect(wordGrid(['kesir', 'payda', 'pay'], 10, 7).grid).toEqual(a.grid);
    expect(wordGrid(['uzunsözcükler'], 8, 1).missed).toEqual(['UZUNSÖZCÜKLER']);
    expect(seeded(3)()).toBe(seeded(3)());
  });

  it('plays memory: a matching pair stays open', () => {
    TestBed.configureTestingModule({ imports: [GameEditorComponent] });
    const fixture = TestBed.createComponent(GameEditorComponent);
    fixture.componentRef.setInput('value', { ...newGameBody('memory'), pairs: [{ a: '1/2', b: '0,5' }, { a: '1/4', b: '0,25' }] });
    fixture.detectChanges();
    const game = fixture.componentInstance;
    const deck = game.deck();
    const first = 0; const mate = deck.findIndex((c, i) => i !== first && c.pair === deck[first].pair);
    const other = deck.findIndex(c => c.pair !== deck[first].pair);
    game.flip(first); game.flip(other);
    expect(game.solved()).toEqual([]);
    game.flip(first); game.flip(mate);
    expect(game.solved()).toEqual([deck[first].pair]);
    expect(game.moves()).toBe(2);
  });
});
