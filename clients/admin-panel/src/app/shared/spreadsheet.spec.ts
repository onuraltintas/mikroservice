import { blobBytes, csvToRows, rowsToCsv, rowsToXlsx, spreadsheetAsCsvText, xlsxToRows } from './spreadsheet';

// 07.12.2026: CSV out, Excel in and out, without a library.
describe('spreadsheet', () => {
  it('reads CSV with quotes, a BOM and any separator', () => {
    expect(csvToRows('﻿Ad;Not\r\n"Yılmaz; Ali";"çift ""tırnak"""\r\n')).toEqual([['Ad', 'Not'], ['Yılmaz; Ali', 'çift "tırnak"']]);
    expect(csvToRows('a,b\n1,2\n')).toEqual([['a', 'b'], ['1', '2']]);
    expect(csvToRows('a\tb\n1\t2')).toEqual([['a', 'b'], ['1', '2']]);
  });

  it('writes CSV that reads back the same', () => {
    const rows = [['Ad', 'Açıklama'], ['Ali', 'a;b "c"\nd']];
    expect(csvToRows(rowsToCsv(rows))).toEqual(rows);
  });

  it('writes an Excel file that reads back, with numbers as numbers and codes as text', async () => {
    const rows = [['Ad', 'Puan', 'Telefon', 'Not'], ['Ayşe & <Ali>', '412,5', '05321112233', ''], ['Veli', '-3', '+90 532', 'Tamam']];
    const blob = rowsToXlsx(rows, 'Öğrenciler');
    const bytes = await blobBytes(blob);
    expect(bytes[0]).toBe(0x50);
    const back = await xlsxToRows(bytes);
    expect(back[0]).toEqual(['Ad', 'Puan', 'Telefon', 'Not']);
    expect(back[1]).toEqual(['Ayşe & <Ali>', '412.5', '05321112233']);
    expect(back[2]).toEqual(['Veli', '-3', '+90 532', 'Tamam']);
    const sheet = new TextDecoder().decode(bytes);
    expect(sheet).toContain('<c r="B2"><v>412.5</v></c>');
    expect(sheet).toContain('t="inlineStr"><is><t xml:space="preserve">05321112233</t>');
  });

  it('turns an uploaded Excel file into the CSV a service expects', async () => {
    const xlsx = rowsToXlsx([['eposta', 'ogretmen_eposta'], ['a@b.co', 'c@d.co']]);
    const file = new File([(await blobBytes(xlsx)).buffer as ArrayBuffer], 'liste.xlsx');
    expect(await spreadsheetAsCsvText(file)).toBe('eposta;ogretmen_eposta\r\na@b.co;c@d.co\r\n');
    const csv = new File(['x;y\n'], 'liste.csv');
    expect(await spreadsheetAsCsvText(csv)).toBe('x;y\n');
  });

  it('reads a compressed Excel file (as Excel itself saves it)', async () => {
    // A minimal workbook zipped with deflate and shared strings, like Excel writes.
    const enc = new TextEncoder();
    const files: Record<string, string> = {
      'xl/workbook.xml': '<workbook xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main" xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships"><sheets><sheet name="A" sheetId="1" r:id="rId9"/></sheets></workbook>',
      'xl/_rels/workbook.xml.rels': '<Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships"><Relationship Id="rId9" Target="worksheets/data.xml"/></Relationships>',
      'xl/sharedStrings.xml': '<sst><si><t>Blok</t></si><si><r><t>Daire</t></r><r><t> No</t></r></si></sst>',
      'xl/worksheets/data.xml': '<worksheet><sheetData><row r="1"><c r="A1" t="s"><v>0</v></c><c r="B1" t="s"><v>1</v></c></row><row r="3"><c r="B3"><v>1.2E-2</v></c></row></sheetData></worksheet>'
    };
    const entries: [string, Uint8Array][] = [];
    for (const [name, text] of Object.entries(files)) {
      const stream = new ReadableStream<Uint8Array>({ start(c) { c.enqueue(enc.encode(text)); c.close(); } })
        .pipeThrough(new CompressionStream('deflate-raw') as unknown as ReadableWritablePair<Uint8Array, Uint8Array>);
      const chunks: Uint8Array[] = []; const r = stream.getReader();
      for (;;) { const { done, value } = await r.read(); if (done) break; chunks.push(value); }
      entries.push([name, concat(chunks)]);
    }
    const rows = await xlsxToRows(zipDeflated(entries, files, enc));
    expect(rows).toEqual([['Blok', 'Daire No'], [], ['', '0.012']]);
  });
});

function concat(parts: Uint8Array[]): Uint8Array { const out = new Uint8Array(parts.reduce((s, p) => s + p.length, 0)); let o = 0; for (const p of parts) { out.set(p, o); o += p.length; } return out; }

/** Test helper: a zip whose entries are deflated (method 8); sizes and CRC are not checked by the reader. */
function zipDeflated(entries: [string, Uint8Array][], plain: Record<string, string>, enc: TextEncoder): Uint8Array {
  const parts: Uint8Array[] = [], central: Uint8Array[] = []; let offset = 0;
  for (const [name, data] of entries) {
    const n = enc.encode(name);
    const l = new DataView(new ArrayBuffer(30)); l.setUint32(0, 0x04034b50, true); l.setUint16(8, 8, true); l.setUint32(18, data.length, true); l.setUint32(22, enc.encode(plain[name]).length, true); l.setUint16(26, n.length, true);
    parts.push(new Uint8Array(l.buffer), n, data);
    const c = new DataView(new ArrayBuffer(46)); c.setUint32(0, 0x02014b50, true); c.setUint16(10, 8, true); c.setUint32(20, data.length, true); c.setUint16(28, n.length, true); c.setUint32(42, offset, true);
    central.push(new Uint8Array(c.buffer), n); offset += 30 + n.length + data.length;
  }
  const size = central.reduce((s, p) => s + p.length, 0);
  const e = new DataView(new ArrayBuffer(22)); e.setUint32(0, 0x06054b50, true); e.setUint16(10, entries.length, true); e.setUint32(12, size, true); e.setUint32(16, offset, true);
  return concat([...parts, ...central, new Uint8Array(e.buffer)]);
}
