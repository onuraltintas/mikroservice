/**
 * 07.12.2026: every table the panels give or take is an Excel file (.xlsx). The services still speak CSV in places; this module
 * turns their CSV into Excel on download and an uploaded Excel file into the CSV they expect, so no service had to change.
 * No library: an .xlsx is a zip of XML files. Writing stores the files uncompressed; reading inflates with the browser's
 * DecompressionStream. Numbers become number cells (so Excel can sum them) unless they look like codes (leading zero, too long).
 */

export type Rows = string[][];

export const XLSX_MIME = 'application/vnd.openxmlformats-officedocument.spreadsheetml.sheet';

// ---------------------------------------------------------------- CSV text

/** CSV text (any of ; , tab; quotes; a BOM) as rows. */
export function csvToRows(text: string): Rows {
  const src = text.replace(/^﻿/, '');
  const firstLine = src.split(/\r?\n/, 1)[0] ?? '';
  const sep = firstLine.includes('\t') ? '\t' : count(firstLine, ';') >= count(firstLine, ',') && firstLine.includes(';') ? ';' : ',';
  const rows: Rows = [];
  let row: string[] = [], cell = '', quoted = false;
  for (let i = 0; i < src.length; i++) {
    const ch = src[i];
    if (quoted) {
      if (ch === '"') { if (src[i + 1] === '"') { cell += '"'; i++; } else quoted = false; }
      else cell += ch;
    } else if (ch === '"' && cell === '') quoted = true;
    else if (ch === sep) { row.push(cell); cell = ''; }
    else if (ch === '\n' || ch === '\r') {
      if (ch === '\r' && src[i + 1] === '\n') i++;
      row.push(cell); rows.push(row); row = []; cell = '';
    } else cell += ch;
  }
  if (cell !== '' || row.length) { row.push(cell); rows.push(row); }
  return rows;
}

/** Rows as CSV text with the separator a service expects; cells with the separator, quotes or line breaks are quoted. */
export function rowsToCsv(rows: Rows, sep = ';'): string {
  return rows.map(r => r.map(c => /["\r\n]/.test(c) || c.includes(sep) ? `"${c.replace(/"/g, '""')}"` : c).join(sep)).join('\r\n') + '\r\n';
}

function count(s: string, ch: string): number { return s.split(ch).length - 1; }

// ---------------------------------------------------------------- writing .xlsx

/** A workbook with one sheet; the first row is bold (the header). */
export function rowsToXlsx(rows: Rows, sheetName = 'Sayfa1'): Blob {
  const enc = new TextEncoder();
  const widths: number[] = [];
  rows.forEach(r => r.forEach((c, i) => { widths[i] = Math.min(60, Math.max(widths[i] ?? 8, (c ?? '').length + 2)); }));
  const cols = widths.length ? `<cols>${widths.map((w, i) => `<col min="${i + 1}" max="${i + 1}" width="${w}" customWidth="1"/>`).join('')}</cols>` : '';
  const body = rows.map((r, ri) => `<row r="${ri + 1}">${r.map((c, ci) => cellXml(c ?? '', ri, ci)).join('')}</row>`).join('');
  const sheet = `<?xml version="1.0" encoding="UTF-8" standalone="yes"?><worksheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main">${rows.length > 1 ? '<sheetViews><sheetView workbookViewId="0"><pane ySplit="1" topLeftCell="A2" activePane="bottomLeft" state="frozen"/></sheetView></sheetViews>' : ''}${cols}<sheetData>${body}</sheetData></worksheet>`;
  const name = xml(sheetName.replace(/[[\]:*?/\\]/g, ' ').slice(0, 31) || 'Sayfa1');
  const files: [string, string][] = [
    ['[Content_Types].xml', '<?xml version="1.0" encoding="UTF-8" standalone="yes"?><Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types"><Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/><Default Extension="xml" ContentType="application/xml"/><Override PartName="/xl/workbook.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml"/><Override PartName="/xl/worksheets/sheet1.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml"/><Override PartName="/xl/styles.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.styles+xml"/></Types>'],
    ['_rels/.rels', '<?xml version="1.0" encoding="UTF-8" standalone="yes"?><Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships"><Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument" Target="xl/workbook.xml"/></Relationships>'],
    ['xl/workbook.xml', `<?xml version="1.0" encoding="UTF-8" standalone="yes"?><workbook xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main" xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships"><sheets><sheet name="${name}" sheetId="1" r:id="rId1"/></sheets></workbook>`],
    ['xl/_rels/workbook.xml.rels', '<?xml version="1.0" encoding="UTF-8" standalone="yes"?><Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships"><Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet" Target="worksheets/sheet1.xml"/><Relationship Id="rId2" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/styles" Target="styles.xml"/></Relationships>'],
    ['xl/styles.xml', '<?xml version="1.0" encoding="UTF-8" standalone="yes"?><styleSheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main"><fonts count="2"><font><sz val="11"/><name val="Calibri"/></font><font><b/><sz val="11"/><name val="Calibri"/></font></fonts><fills count="2"><fill><patternFill patternType="none"/></fill><fill><patternFill patternType="gray125"/></fill></fills><borders count="1"><border/></borders><cellStyleXfs count="1"><xf numFmtId="0" fontId="0" fillId="0" borderId="0"/></cellStyleXfs><cellXfs count="2"><xf numFmtId="0" fontId="0" fillId="0" borderId="0" xfId="0"/><xf numFmtId="0" fontId="1" fillId="0" borderId="0" xfId="0" applyFont="1"/></cellXfs><cellStyles count="1"><cellStyle name="Normal" xfId="0" builtinId="0"/></cellStyles></styleSheet>'],
    ['xl/worksheets/sheet1.xml', sheet]
  ];
  return new Blob([zip(files.map(([n, t]) => [n, enc.encode(t)])).buffer as ArrayBuffer], { type: XLSX_MIME });
}

/** A number cell for plain numbers ("12", "-3.5", "412,5"); text for codes (leading zero, + sign, 16+ digits) and the rest. */
function cellXml(value: string, row: number, col: number): string {
  const ref = colName(col) + (row + 1);
  const style = row === 0 ? ' s="1"' : '';
  const v = value.trim();
  if (row > 0 && /^-?(0|[1-9]\d{0,14})([.,]\d{1,10})?$/.test(v)) return `<c r="${ref}"${style}><v>${v.replace(',', '.')}</v></c>`;
  if (value === '') return '';
  return `<c r="${ref}" t="inlineStr"${style}><is><t xml:space="preserve">${xml(value)}</t></is></c>`;
}

function colName(i: number): string { let s = ''; i++; while (i > 0) { const m = (i - 1) % 26; s = String.fromCharCode(65 + m) + s; i = Math.floor((i - 1) / 26); } return s; }

function xml(s: string): string {
  // eslint-disable-next-line no-control-regex
  return s.replace(/[\u0000-\u0008\u000B\u000C\u000E-\u001F]/g, '').replace(/&/g, '&amp;').replace(/</g, '&lt;').replace(/>/g, '&gt;').replace(/"/g, '&quot;');
}

const CRC_TABLE = (() => { const t = new Uint32Array(256); for (let n = 0; n < 256; n++) { let c = n; for (let k = 0; k < 8; k++) c = c & 1 ? 0xEDB88320 ^ (c >>> 1) : c >>> 1; t[n] = c >>> 0; } return t; })();
function crc32(b: Uint8Array): number { let c = 0xFFFFFFFF; for (let i = 0; i < b.length; i++) c = CRC_TABLE[(c ^ b[i]) & 0xFF] ^ (c >>> 8); return (c ^ 0xFFFFFFFF) >>> 0; }

/** A zip with stored (uncompressed) entries. */
function zip(files: [string, Uint8Array][]): Uint8Array {
  const enc = new TextEncoder();
  const parts: Uint8Array[] = []; const central: Uint8Array[] = [];
  let offset = 0;
  for (const [name, data] of files) {
    const n = enc.encode(name), crc = crc32(data);
    const local = new DataView(new ArrayBuffer(30));
    local.setUint32(0, 0x04034b50, true); local.setUint16(4, 20, true); local.setUint16(6, 0x0800, true); local.setUint16(8, 0, true);
    local.setUint32(14, crc, true); local.setUint32(18, data.length, true); local.setUint32(22, data.length, true); local.setUint16(26, n.length, true);
    parts.push(new Uint8Array(local.buffer), n, data);
    const cd = new DataView(new ArrayBuffer(46));
    cd.setUint32(0, 0x02014b50, true); cd.setUint16(4, 20, true); cd.setUint16(6, 20, true); cd.setUint16(8, 0x0800, true);
    cd.setUint32(16, crc, true); cd.setUint32(20, data.length, true); cd.setUint32(24, data.length, true); cd.setUint16(28, n.length, true); cd.setUint32(42, offset, true);
    central.push(new Uint8Array(cd.buffer), n);
    offset += 30 + n.length + data.length;
  }
  const cdSize = central.reduce((s, p) => s + p.length, 0);
  const end = new DataView(new ArrayBuffer(22));
  end.setUint32(0, 0x06054b50, true); end.setUint16(8, files.length, true); end.setUint16(10, files.length, true); end.setUint32(12, cdSize, true); end.setUint32(16, offset, true);
  const all = [...parts, ...central, new Uint8Array(end.buffer)];
  const out = new Uint8Array(all.reduce((s, p) => s + p.length, 0));
  let o = 0; for (const p of all) { out.set(p, o); o += p.length; }
  return out;
}

// ---------------------------------------------------------------- reading .xlsx

export function isXlsx(bytes: Uint8Array): boolean { return bytes.length > 3 && bytes[0] === 0x50 && bytes[1] === 0x4B; }

/** The first sheet of an .xlsx as text rows (numbers as Excel stores them, e.g. 412.5); empty cells keep their column. */
export async function xlsxToRows(data: ArrayBuffer | Uint8Array): Promise<Rows> {
  const bytes = data instanceof Uint8Array ? data : new Uint8Array(data);
  if (!isXlsx(bytes)) throw new Error('Dosya bir Excel (.xlsx) dosyası değil. Eski .xls dosyasını Excel\'de .xlsx olarak kaydedin.');
  const entries = readZip(bytes);
  const text = async (name: string) => { const e = entries.get(name); return e ? new TextDecoder().decode(await inflate(bytes, e)) : null; };
  const parse = (s: string) => new DOMParser().parseFromString(s, 'application/xml');
  let sheetPath = 'xl/worksheets/sheet1.xml';
  const wb = await text('xl/workbook.xml'), rels = await text('xl/_rels/workbook.xml.rels');
  if (wb && rels) {
    const first = parse(wb).getElementsByTagName('sheet')[0];
    const rid = first?.getAttribute('r:id') ?? first?.getAttributeNS('http://schemas.openxmlformats.org/officeDocument/2006/relationships', 'id');
    const rel = Array.from(parse(rels).getElementsByTagName('Relationship')).find(r => r.getAttribute('Id') === rid);
    const target = rel?.getAttribute('Target');
    if (target) sheetPath = target.startsWith('/') ? target.slice(1) : 'xl/' + target.replace(/^\.\//, '');
  }
  const sharedXml = await text('xl/sharedStrings.xml');
  const shared = sharedXml ? Array.from(parse(sharedXml).getElementsByTagName('si')).map(si => Array.from(si.getElementsByTagName('t')).map(t => t.textContent ?? '').join('')) : [];
  const sheetXml = await text(sheetPath);
  if (!sheetXml) throw new Error('Excel dosyasında sayfa bulunamadı.');
  const rows: Rows = [];
  for (const r of Array.from(parse(sheetXml).getElementsByTagName('row'))) {
    const index = Number(r.getAttribute('r')) || rows.length + 1;
    while (rows.length < index - 1) rows.push([]);
    const cells: string[] = [];
    for (const c of Array.from(r.getElementsByTagName('c'))) {
      const ref = c.getAttribute('r'); const col = ref ? colIndex(ref) : cells.length;
      while (cells.length < col) cells.push('');
      const t = c.getAttribute('t'); const v = c.getElementsByTagName('v')[0]?.textContent ?? '';
      cells[col] = t === 's' ? shared[Number(v)] ?? '' : t === 'inlineStr' ? Array.from(c.getElementsByTagName('t')).map(x => x.textContent ?? '').join('') : t === 'b' ? (v === '1' ? '1' : '0') : number(v);
    }
    rows.push(cells);
    if (rows.length > 20000) throw new Error('Excel dosyası çok büyük (en çok 20.000 satır).');
  }
  return rows;
}

/** Excel's "1.2E-2" and "412.49999999999994" written as people expect ("0.012", "412.5"). */
function number(v: string): string {
  if (!/^-?[\d.]+(E[-+]?\d+)?$/i.test(v)) return v;
  const n = Number(v); if (!Number.isFinite(n)) return v;
  return String(Number(n.toPrecision(15)));
}

function colIndex(ref: string): number { let n = 0; for (const ch of ref) { if (ch < 'A' || ch > 'Z') break; n = n * 26 + (ch.charCodeAt(0) - 64); } return n - 1; }

interface ZipEntry { method: number; offset: number; size: number; }

function readZip(b: Uint8Array): Map<string, ZipEntry> {
  const dv = new DataView(b.buffer, b.byteOffset, b.byteLength);
  let eocd = -1;
  for (let i = b.length - 22; i >= Math.max(0, b.length - 65557); i--) if (dv.getUint32(i, true) === 0x06054b50) { eocd = i; break; }
  if (eocd < 0) throw new Error('Excel dosyası okunamadı.');
  const total = dv.getUint16(eocd + 10, true); let p = dv.getUint32(eocd + 16, true);
  const map = new Map<string, ZipEntry>(); const dec = new TextDecoder();
  for (let i = 0; i < total; i++) {
    if (dv.getUint32(p, true) !== 0x02014b50) break;
    const method = dv.getUint16(p + 10, true), size = dv.getUint32(p + 20, true);
    const nameLen = dv.getUint16(p + 28, true), extra = dv.getUint16(p + 30, true), comment = dv.getUint16(p + 32, true);
    const local = dv.getUint32(p + 42, true);
    const name = dec.decode(b.subarray(p + 46, p + 46 + nameLen));
    const dataStart = local + 30 + dv.getUint16(local + 26, true) + dv.getUint16(local + 28, true);
    map.set(name, { method, offset: dataStart, size });
    p += 46 + nameLen + extra + comment;
  }
  return map;
}

async function inflate(b: Uint8Array, e: ZipEntry): Promise<Uint8Array> {
  const raw = b.slice(e.offset, e.offset + e.size);
  if (e.method === 0) return raw;
  if (e.method !== 8) throw new Error('Excel dosyası okunamadı (desteklenmeyen sıkıştırma).');
  const source = new ReadableStream<Uint8Array>({ start(c) { c.enqueue(raw); c.close(); } });
  const reader = source.pipeThrough(new DecompressionStream('deflate-raw') as unknown as ReadableWritablePair<Uint8Array, Uint8Array>).getReader();
  const chunks: Uint8Array[] = []; let length = 0;
  for (;;) { const { done, value } = await reader.read(); if (done) break; chunks.push(value); length += value.length; }
  const out = new Uint8Array(length); let o = 0; for (const c of chunks) { out.set(c, o); o += c.length; }
  return out;
}

// ---------------------------------------------------------------- downloads and uploads

/** A Blob or File's bytes (FileReader where Blob.arrayBuffer is missing). */
export function blobBytes(blob: Blob): Promise<Uint8Array> {
  if (typeof blob.arrayBuffer === 'function') return blob.arrayBuffer().then(b => new Uint8Array(b));
  return new Promise((resolve, reject) => {
    const r = new FileReader();
    r.onload = () => resolve(new Uint8Array(r.result as ArrayBuffer));
    r.onerror = () => reject(r.error);
    r.readAsArrayBuffer(blob);
  });
}

/** Saves a workbook; a ".csv" name becomes ".xlsx". */
export function saveXlsx(rows: Rows, fileName: string, sheetName?: string): void {
  const name = fileName.replace(/\.(csv|xlsx)$/i, '') + '.xlsx';
  const url = URL.createObjectURL(rowsToXlsx(rows, sheetName));
  const a = document.createElement('a'); a.href = url; a.download = name; a.click();
  setTimeout(() => URL.revokeObjectURL(url), 2000);
}

/** A CSV a service returned (or a page built), saved as Excel. */
export async function saveCsvAsXlsx(csv: Blob | string, fileName: string, sheetName?: string): Promise<void> {
  const text = typeof csv === 'string' ? csv : new TextDecoder().decode(await blobBytes(csv));
  // CSV writers put an apostrophe before a cell that looks like a formula; an Excel text cell never runs, so it goes.
  const rows = csvToRows(text).map(r => r.map(c => /^'[=+\-@]/.test(c) ? c.slice(1) : c));
  saveXlsx(rows.filter((r, i, all) => i < all.length - 1 || r.some(c => c !== '')), fileName, sheetName);
}

/**
 * An uploaded Excel file as the CSV text a service expects (a CSV file is passed through unchanged). Services that read the
 * CSV line by line get line breaks inside a cell as spaces (singleLine).
 */
export async function spreadsheetAsCsvText(file: File, sep = ';', singleLine = false): Promise<string> {
  const bytes = await blobBytes(file);
  if (isXlsx(bytes)) {
    const rows = trimRows(await xlsxToRows(bytes));
    return rowsToCsv(singleLine ? rows.map(r => r.map(c => c.replace(/\s*[\r\n]+\s*/g, ' '))) : rows, sep);
  }
  if (bytes.length > 7 && bytes[0] === 0xD0 && bytes[1] === 0xCF) throw new Error('Eski Excel (.xls) dosyası okunamıyor. Excel\'de "Farklı kaydet → Excel Çalışma Kitabı (.xlsx)" ile kaydedin.');
  return new TextDecoder().decode(bytes).replace(/^﻿/, '');
}

/** An uploaded Excel file as a CSV File for services that take a .csv upload. */
export async function spreadsheetAsCsvFile(file: File, sep = ';', singleLine = false): Promise<File> {
  const text = await spreadsheetAsCsvText(file, sep, singleLine);
  return new File(['﻿' + text], file.name.replace(/\.(xlsx|csv)$/i, '') + '.csv', { type: 'text/csv' });
}

/** Empty trailing rows and cells dropped. */
function trimRows(rows: Rows): Rows {
  const out = rows.map(r => { const c = [...r]; while (c.length && c[c.length - 1].trim() === '') c.pop(); return c; });
  while (out.length && out[out.length - 1].length === 0) out.pop();
  return out;
}

export const EXCEL_ACCEPT = `.xlsx,${XLSX_MIME}`;
