import { HttpErrorResponse } from '@angular/common/http';
import { BodyIssue } from './content-studio.service';

/**
 * The studio pages' common look (10.12.2026, kullanıcı isteği: daha anlaşılır, modern ve canlı). eduivme's --ds tokens
 * (light and dark come from the tokens), white raised cards on the tinted page, 44 px controls with a visible focus ring,
 * status badges in their meaning's soft colour; no raw colours. Motion is off when the user asks for less.
 */
export const STUDIO_STYLES = `
  .studio{display:grid;gap:1rem;color:var(--ds-text,var(--ui-text))}
  .studio h2{margin:0;font-size:1.5rem;font-weight:700;letter-spacing:-.01em}.studio h3{margin:.25rem 0;font-size:1.05rem;font-weight:700}
  .card{padding:1.1rem 1.25rem;border:0;border-radius:var(--ds-radius-card,16px);background:var(--ds-surface,var(--ui-surface));box-shadow:var(--ds-shadow-raised,var(--ui-shadow-sm))}
  .row{display:flex;flex-wrap:wrap;gap:.6rem;align-items:end}.spacer{flex:1}
  label{display:grid;gap:.3rem;font-size:.875rem;font-weight:600}
  .check{display:flex;align-items:center;gap:.45rem;min-height:40px;font-weight:500;cursor:pointer}
  input[type=checkbox],input[type=radio]{accent-color:var(--ds-primary,var(--ui-brand));width:1.05rem;height:1.05rem;min-height:0;padding:0}
  input:not([type=checkbox]):not([type=radio]):not([type=file]),select,textarea{font:inherit;font-weight:400;border:1px solid var(--ds-line,var(--ui-border));border-radius:10px;
    padding:.55rem .8rem;min-height:44px;box-sizing:border-box;max-width:100%;background-color:var(--ds-surface,var(--ui-surface));color:var(--ds-text,var(--ui-text));
    transition:border-color .15s ease,box-shadow .15s ease}
  select{appearance:none;padding-right:2.2rem;cursor:pointer;
    background-image:linear-gradient(45deg,transparent 50%,var(--ds-muted) 50%),linear-gradient(135deg,var(--ds-muted) 50%,transparent 50%);
    background-position:calc(100% - 1.05rem) 52%,calc(100% - .75rem) 52%;background-size:.3rem .3rem,.3rem .3rem;background-repeat:no-repeat}
  :is(input,select,textarea):hover:not(:disabled){border-color:var(--ds-field,var(--ui-border-strong))}
  :is(input,select,textarea):focus-visible{outline:none;border-color:var(--ds-focus,var(--ui-brand));box-shadow:0 0 0 3px color-mix(in srgb,var(--ds-accent,#F2B33D) 45%,transparent)}
  :is(input,select,textarea):disabled{background-color:var(--ds-soft,var(--ui-surface-muted));color:var(--ds-muted);cursor:not-allowed}
  textarea{width:100%;line-height:1.5}
  button,a.button,summary.button{font:inherit;font-weight:600;font-size:.9rem;cursor:pointer;display:inline-flex;align-items:center;justify-content:center;gap:.4rem;min-height:44px;
    padding:.5rem 1rem;border-radius:10px;border:1px solid var(--ds-line,var(--ui-border));background:var(--ds-surface,var(--ui-surface));color:var(--ds-text,var(--ui-text));
    text-decoration:none;box-sizing:border-box;max-width:100%;transition:transform .15s ease,box-shadow .15s ease,background-color .15s ease,border-color .15s ease}
  :is(button,a.button,summary.button):hover:not(:disabled){border-color:var(--ds-field,var(--ui-border-strong));transform:translateY(-1px);box-shadow:var(--ds-shadow,none)}
  :is(button,a.button):active:not(:disabled){transform:none;box-shadow:none}
  :is(button,a.button).primary{background:var(--ds-primary,var(--ui-brand));border-color:var(--ds-primary,var(--ui-brand));color:var(--ds-on-primary,#fff)}
  :is(button,a.button).primary:hover:not(:disabled){background:var(--ds-primary-hover,var(--ui-brand-hover))}
  :is(button,a.button).danger{color:var(--ds-danger);border-color:var(--ds-danger-line,var(--ds-danger))}
  :is(button,a.button).quiet{border-color:transparent;background:transparent}
  button:disabled{opacity:.5;cursor:not-allowed}
  :is(button,a,input,select,textarea,summary):focus-visible{outline:2px solid var(--ds-focus,var(--ui-brand));outline-offset:2px}
  table{border-collapse:separate;border-spacing:0;width:100%}
  th{font-size:.8rem;font-weight:600;color:var(--ds-muted);background:var(--ds-soft,var(--ui-surface-muted));text-align:left;padding:.55rem .7rem}
  th:first-child{border-radius:10px 0 0 10px}th:last-child{border-radius:0 10px 10px 0}
  td{border-bottom:1px solid var(--ds-line,var(--ui-border));padding:.6rem .7rem;text-align:left;vertical-align:top}
  tbody tr{transition:background-color .15s ease}tbody tr:hover{background:color-mix(in srgb,var(--ds-soft) 60%,transparent)}
  td.num{font-variant-numeric:tabular-nums}.muted{color:var(--ds-muted,var(--ui-text-muted))}small{color:var(--ds-muted,var(--ui-text-muted))}
  .badge{display:inline-flex;align-items:center;gap:.3rem;font-size:.78rem;font-weight:600;border:0;border-radius:999px;padding:.15rem .6rem;white-space:nowrap;
    background:var(--ds-soft);color:var(--ds-text)}
  .badge::before{content:'';width:.45rem;height:.45rem;border-radius:999px;background:currentColor;opacity:.8}
  .badge.Draft{background:var(--ds-soft);color:var(--ds-muted)}.badge.InReview{background:var(--ds-warning-soft);color:var(--ds-warning)}
  .badge.Approved{background:var(--ds-info-soft);color:var(--ds-info)}.badge.Published{background:var(--ds-success-soft);color:var(--ds-success)}
  .badge.Retired{background:var(--ds-danger-soft);color:var(--ds-danger)}
  [role=alert]{color:var(--ds-danger,var(--ui-danger))}.ok{color:var(--ds-success,var(--ui-success))}
  div[role=alert],p[role=alert]{padding:.7rem 1rem;border-radius:10px;background:var(--ds-danger-soft);margin:0}
  .issues{margin:.25rem 0;padding-left:1.1rem}.issues code{font-size:.8rem;padding:.05rem .35rem;border-radius:5px;background:var(--ds-soft)}
  details>summary{cursor:pointer}
  @media (prefers-reduced-motion: reduce){*{transition:none!important;animation:none!important}}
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

export interface AskTextOptions {
  title: string; label: string; hint?: string; placeholder?: string; confirm?: string; required?: string;
  /** A picture shown above the field (the image the alternative text is for). */
  image?: Blob; mono?: boolean;
}

const ASK_STYLE = `
dialog.studio-ask{border:0;padding:0;border-radius:var(--ds-radius-card,16px);background:var(--ds-surface,#fff);color:var(--ds-text,inherit);
  box-shadow:var(--ds-shadow-hover,0 18px 40px rgb(0 0 0 / .2));width:min(32rem,calc(100vw - 2rem));font-family:inherit}
dialog.studio-ask::backdrop{background:rgb(15 23 42 / .45)}
dialog.studio-ask form{display:grid;gap:.85rem;padding:1.25rem}
dialog.studio-ask h2{margin:0;font-size:1.1rem}dialog.studio-ask p{margin:0;color:var(--ds-muted);font-size:.875rem}
dialog.studio-ask img{max-width:100%;max-height:12rem;object-fit:contain;border-radius:10px;background:var(--ds-soft)}
dialog.studio-ask label{display:grid;gap:.3rem;font-weight:600;font-size:.875rem}
dialog.studio-ask textarea{font:inherit;font-weight:400;min-height:5rem;padding:.6rem .8rem;border-radius:10px;border:1px solid var(--ds-line);background:var(--ds-surface);color:var(--ds-text);resize:vertical}
dialog.studio-ask textarea.mono{font-family:var(--ui-font-mono,monospace)}
dialog.studio-ask textarea:focus-visible{outline:none;border-color:var(--ds-focus);box-shadow:0 0 0 3px color-mix(in srgb,var(--ds-accent,#F2B33D) 45%,transparent)}
dialog.studio-ask .err{color:var(--ds-danger)}
dialog.studio-ask .acts{display:flex;justify-content:flex-end;gap:.5rem}
dialog.studio-ask button{font:inherit;font-weight:600;min-height:44px;padding:.5rem 1rem;border-radius:10px;border:1px solid var(--ds-line);background:var(--ds-surface);color:var(--ds-text);cursor:pointer}
dialog.studio-ask button.primary{background:var(--ds-primary);border-color:var(--ds-primary);color:var(--ds-on-primary)}
dialog.studio-ask button:focus-visible{outline:2px solid var(--ds-focus);outline-offset:2px}`;

/**
 * 10.12.2026: the studio's own small dialog for one piece of text (an image's alternative text, a formula), in place of the
 * browser's prompt box: it matches the panel, shows the picture, explains why the text is needed and says what is missing.
 * Resolves with the trimmed text, or null when cancelled.
 */
export function askText(options: AskTextOptions): Promise<string | null> {
  if (typeof document === 'undefined') return Promise.resolve(null);
  if (!document.getElementById('studio-ask-style')) {
    const style = document.createElement('style'); style.id = 'studio-ask-style'; style.textContent = ASK_STYLE; document.head.appendChild(style);
  }
  const dialog = document.createElement('dialog');
  dialog.className = 'studio-ask';
  const host = document.querySelector('[data-brand]') ?? document.body;
  const uid = `ask${Date.now()}`;
  dialog.setAttribute('aria-labelledby', `${uid}-t`);
  const form = document.createElement('form'); form.method = 'dialog';
  const title = document.createElement('h2'); title.id = `${uid}-t`; title.textContent = options.title; form.append(title);
  let url: string | null = null;
  if (options.image) { url = URL.createObjectURL(options.image); const img = document.createElement('img'); img.src = url; img.alt = ''; form.append(img); }
  const label = document.createElement('label'); label.textContent = options.label;
  const field = document.createElement('textarea'); field.rows = 3; field.placeholder = options.placeholder ?? ''; if (options.mono) field.className = 'mono';
  label.append(field); form.append(label);
  if (options.hint) { const hint = document.createElement('p'); hint.textContent = options.hint; form.append(hint); }
  const err = document.createElement('p'); err.className = 'err'; err.setAttribute('role', 'alert'); form.append(err);
  const acts = document.createElement('div'); acts.className = 'acts';
  const cancel = document.createElement('button'); cancel.type = 'button'; cancel.textContent = 'Vazgeç';
  const ok = document.createElement('button'); ok.type = 'submit'; ok.className = 'primary'; ok.textContent = options.confirm ?? 'Ekle';
  acts.append(cancel, ok); form.append(acts); dialog.append(form); host.append(dialog);
  return new Promise(resolve => {
    let result: string | null = null;
    const close = () => { dialog.close(); };
    cancel.addEventListener('click', close);
    field.addEventListener('keydown', e => { if (e.key === 'Enter' && !e.shiftKey && !options.mono) { e.preventDefault(); form.requestSubmit(); } });
    form.addEventListener('submit', e => {
      const text = field.value.trim();
      if (!text) { e.preventDefault(); err.textContent = options.required ?? 'Bu alan boş bırakılamaz.'; field.focus(); return; }
      result = text;
    });
    dialog.addEventListener('close', () => { if (url) URL.revokeObjectURL(url); dialog.remove(); resolve(result); });
    dialog.showModal(); field.focus();
  });
}
