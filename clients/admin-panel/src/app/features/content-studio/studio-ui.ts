import { HttpErrorResponse } from '@angular/common/http';
import { BodyIssue } from './content-studio.service';

/** The studio pages' common look, in the admin panel's tokens. */
export const STUDIO_STYLES = `
  .studio{display:grid;gap:1rem}.studio h2{margin:0}.studio h3{margin:.25rem 0}
  .card{padding:1rem;border:1px solid var(--ui-brand-soft);border-radius:.75rem;background:var(--ui-surface,transparent)}
  .row{display:flex;flex-wrap:wrap;gap:.5rem;align-items:end}.spacer{flex:1}
  label{display:grid;gap:.25rem}.check{display:flex;align-items:center;gap:.35rem;min-height:40px}
  input,select,textarea,button,a.button{font:inherit;border:1px solid var(--ui-brand);border-radius:.4rem;padding:.45rem .7rem;min-height:44px;box-sizing:border-box;max-width:100%}
  textarea{width:100%}button,a.button{cursor:pointer;background:transparent;color:inherit;text-decoration:none;display:inline-flex;align-items:center;justify-content:center}
  button.primary,a.button.primary{background:var(--ui-brand);color:var(--ui-on-brand,#fff)}button:disabled{opacity:.5;cursor:not-allowed}
  button:focus-visible,a:focus-visible,input:focus-visible,select:focus-visible,textarea:focus-visible{outline:2px solid var(--ui-brand);outline-offset:2px}
  table{border-collapse:collapse;width:100%}th,td{border-bottom:1px solid var(--ui-brand-soft);padding:.45rem .6rem;text-align:left;vertical-align:top}
  td.num{font-variant-numeric:tabular-nums}.muted{color:var(--ui-text-muted)}small{color:var(--ui-text-muted)}
  .badge{display:inline-block;font-size:.8rem;border:1px solid var(--ui-brand-soft);border-radius:999px;padding:.05rem .55rem;white-space:nowrap}
  .badge.Draft{border-color:var(--ui-text-muted)}.badge.InReview{border-color:var(--ui-warning,#b45309)}.badge.Approved{border-color:var(--ui-brand)}
  .badge.Published{border-color:var(--ui-success,#15803d);font-weight:600}.badge.Retired{opacity:.7}
  [role=alert]{color:var(--ui-danger)}.ok{color:var(--ui-success,inherit)}
  .issues{margin:.25rem 0;padding-left:1.1rem}.issues code{font-size:.85rem}
`;

/** A readable Turkish message from a failed studio call. */
export function problemText(error: unknown, fallback = 'İşlem tamamlanamadı. Biraz sonra yeniden deneyin.'): string {
  if (error instanceof HttpErrorResponse) {
    if (error.status === 0) return 'Sunucuya ulaşılamadı. Bağlantınızı denetleyip yeniden deneyin.';
    if (error.status === 409) return 'Bu içerik siz düzenlerken başka biri tarafından değiştirildi. Sayfayı yenileyin; değişiklikleriniz tarayıcıda saklı.';
    if (error.status === 403) return error.error?.message ?? 'Bu işlem için yetkiniz yok.';
    const body = error.error;
    if (body && typeof body === 'object') return body.message ?? body.detail ?? body.title ?? fallback;
  }
  return fallback;
}

/** The rule issues of a 400 (path, code, message), when the server sent them. */
export function problemIssues(error: unknown): BodyIssue[] {
  return error instanceof HttpErrorResponse && Array.isArray(error.error?.issues) ? error.error.issues : [];
}

/** Saves a downloaded file under a name. */
export function downloadBlob(blob: Blob, name: string) {
  const url = URL.createObjectURL(blob);
  const a = document.createElement('a'); a.href = url; a.download = name; a.click();
  setTimeout(() => URL.revokeObjectURL(url), 1000);
}
