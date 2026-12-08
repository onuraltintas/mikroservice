import { TestBed } from '@angular/core/testing';
import { renderDoc, slotsOf } from './rich-text';
import { InteractionEditorComponent, newInteraction, slotKind } from './interaction-editor';
import { BoardEditorComponent } from './board-editor';

describe('İçerik Stüdyosu yanıt türleri', () => {
  function setup(value: Record<string, unknown> & { type: string }, slots = { gaps: [] as string[], hottext: [] as { id: string; text?: string }[] }) {
    TestBed.configureTestingModule({ imports: [InteractionEditorComponent] });
    const fixture = TestBed.createComponent(InteractionEditorComponent);
    fixture.componentRef.setInput('value', value);
    fixture.componentRef.setInput('slots', slots);
    const emitted: Record<string, unknown>[] = [];
    fixture.componentInstance.changed.subscribe(x => { emitted.push(x); fixture.componentRef.setInput('value', x); });
    fixture.detectChanges();
    return { fixture, editor: fixture.componentInstance, emitted, last: () => emitted[emitted.length - 1] };
  }

  it('finds the gaps and hottext of a text in reading order and knows which types use them', () => {
    const doc = { type: 'doc', content: [{ type: 'paragraph', content: [{ type: 'gap', attrs: { id: 'g2' } }, { type: 'text', text: ' ve ' },
      { type: 'hottext', attrs: { id: 'h1', text: 'kedi' } }, { type: 'gap', attrs: { id: 'g1' } }] }] };
    expect(slotsOf(doc, 'gap').map(x => x.id)).toEqual(['g2', 'g1']);
    expect(slotsOf(doc, 'hottext')).toEqual([{ id: 'h1', text: 'kedi' }]);
    expect([slotKind('gapDrag'), slotKind('hottext'), slotKind('single')]).toEqual(['gap', 'hottext', null]);
    expect(renderDoc(doc)).toContain('data-hottext="h1">kedi</span>');
  });

  it('writes gap answers only for the gaps still in the text', () => {
    const { editor, last } = setup({ ...newInteraction('gapText'), gaps: [{ id: 'old', accepted: ['x'] }] }, { gaps: ['g1', 'g2'], hottext: [] });
    expect(editor.gapRows().map(r => r.id)).toEqual(['g1', 'g2']);
    editor.setGap('g2', { accepted: ['5'] });
    expect(last()['gaps']).toEqual([{ id: 'g2', accepted: ['5'] }]);
    editor.setGap('g2', { caseSensitive: true });
    expect(last()['gaps']).toEqual([{ id: 'g2', accepted: ['5'], caseSensitive: true }]);
  });

  it('a drag card removed from the list leaves its gaps without an answer', () => {
    const { editor, last } = setup({ ...newInteraction('gapDrag'), gaps: [{ id: 'g1', correct: 't2' }] }, { gaps: ['g1'], hottext: [] });
    editor.removeItem('tokens', 1);
    expect(last()['gaps']).toEqual([{ id: 'g1', correct: null }]);
  });

  it('matches one to one unless one to many is on', () => {
    const { editor, last } = setup(newInteraction('match'));
    editor.togglePair('l1', 'r1');
    editor.togglePair('l1', 'r2');
    expect(last()['pairs']).toEqual([{ left: 'l1', right: 'r2' }]);
    editor.set('oneToMany', true);
    editor.togglePair('l1', 'r1');
    expect(last()['pairs']).toEqual([{ left: 'l1', right: 'r2' }, { left: 'l1', right: 'r1' }]);
    editor.removeItem('right', 1);
    expect(last()['pairs']).toEqual([{ left: 'l1', right: 'r1' }]);
  });

  it('keeps the correct order with the written order', () => {
    const { editor, last } = setup(newInteraction('order'));
    editor.move(0, 1);
    expect(last()['correctOrder']).toEqual(['o2', 'o1', 'o3']);
    editor.addItem('items', 'o');
    expect(last()['correctOrder']).toEqual(['o2', 'o1', 'o3', 'o4']);
    editor.removeItem('items', 0);
    expect(last()['correctOrder']).toEqual(['o1', 'o3', 'o4']);
  });

  it('a removed group takes its items back to no group', () => {
    const { editor, last } = setup({ ...newInteraction('classify'), correct: { i1: 'c2' } });
    editor.setMap('i1', 'c1');
    expect(last()['correct']).toEqual({ i1: 'c1' });
    editor.removeItem('categories', 0);
    expect(last()['correct']).toEqual({});
  });

  it('keeps chart values with their categories and upload types from the allowed list', () => {
    const chart = setup(newInteraction('chart'));
    chart.editor.addCategory(); chart.editor.addCategory();
    chart.editor.setCategory(0, 'Pazartesi'); chart.editor.setChartValue(1, 7);
    expect(chart.last()['categories']).toEqual(['Pazartesi', '']);
    expect(chart.last()['answer']).toEqual([null, 7]);
    chart.editor.removeCategory(0);
    expect(chart.last()['answer']).toEqual([7]);
    TestBed.resetTestingModule();
    const upload = setup(newInteraction('upload'));
    upload.editor.toggleAccept('application/pdf');
    expect(upload.last()['accept']).toEqual(['image/jpeg', 'image/png']);
    expect(upload.editor.hasRubric()).toBe(true);
  });

  it('shows a chemistry answer with mhchem', () => {
    const { editor } = setup(newInteraction('chemFormula'));
    expect(renderDoc(editor.ce('2H2 + O2 -> 2H2O'))).toContain('class="katex"');
    expect(renderDoc(editor.ce('2H2 + O2 -> 2H2O'))).not.toContain('katex-error');
  });

  it('draws hotspot regions, numbers them and forgets a removed region in the answer', () => {
    const { editor, last } = setup(newInteraction('hotspot'));
    editor.addRegion([0.1, 0.1, 0.3, 0.3]); editor.addRegion([0.5, 0.5, 0.7, 0.7]);
    expect((last()['regions'] as { id: string }[]).map(r => r.id)).toEqual(['b1', 'b2']);
    editor.toggleCorrect('b2');
    editor.setRegion(1, '0.5, 0.5, 2, 0.7');
    expect((last()['regions'] as { coords: number[] }[])[1].coords).toEqual([0.5, 0.5, 0.7, 0.7]);
    editor.removeRegion(1);
    expect(last()['correct']).toEqual([]);
  });

  it('switching how labels are written keeps the label positions only', () => {
    const { editor, last } = setup(newInteraction('imageLabel'));
    editor.addTarget({ x: 0.2, y: 0.4 });
    editor.setTarget(0, { accepted: ['kalp'] });
    editor.setLabelMode('drag');
    expect(last()['targets']).toEqual([{ id: 'e1', x: 0.2, y: 0.4 }]);
    expect((last()['tokens'] as unknown[]).length).toBe(1);
  });

  it('turns board clicks into the expected objects', () => {
    TestBed.configureTestingModule({ imports: [BoardEditorComponent] });
    const fixture = TestBed.createComponent(BoardEditorComponent);
    let expected: unknown[] = [];
    fixture.componentInstance.expectedChanged.subscribe(x => { expected = x; fixture.componentRef.setInput('expected', x); });
    fixture.detectChanges();
    const board = fixture.componentInstance;
    board.choose('circle'); board.click([0, 0]); board.click([3, 4]);
    expect(expected).toEqual([{ kind: 'circle', center: [0, 0], radius: 5 }]);
    board.choose('polygon'); board.click([0, 0]); board.click([2, 0]); board.click([2, 2]); board.click([0, 0]);
    expect(expected[1]).toEqual({ kind: 'polygon', points: [[0, 0], [2, 0], [2, 2]] });
    board.choose('function'); board.expression = 'x^2'; board.addFunction();
    expect(expected[2]).toEqual({ kind: 'function', expression: 'x^2' });
  });
});
