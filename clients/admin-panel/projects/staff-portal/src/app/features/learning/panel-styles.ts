/** The panel's look, shared with İçeriklerim (component styles are scoped). */
export const LEARNING_PANEL_STYLES = `.lp{display:grid;gap:16px;margin-top:16px}.lp-head h2{margin:0}.lp-head p{margin:4px 0 0;color:var(--ds-muted)}
    .lp-grid{display:grid;gap:16px;grid-template-columns:repeat(auto-fit,minmax(280px,1fr))}
    .lp-card{background:var(--ds-surface);border:1px solid var(--ds-line);border-radius:var(--ds-radius,12px);padding:16px 18px;box-shadow:var(--ds-shadow)}
    .lp-card h3{margin:0 0 8px}.lp-list{list-style:none;margin:0 0 12px;padding:0;display:grid;gap:4px}
    .lp-row{display:flex;justify-content:space-between;width:100%;padding:10px 12px;min-height:44px;border:1px solid transparent;border-radius:8px;background:transparent;color:var(--ds-text);cursor:pointer;text-align:left}
    .lp-row.on{background:var(--ds-soft);border-color:var(--ds-primary)}.lp-row small,.lp-muted{color:var(--ds-muted)}
    .lp-member{display:flex;justify-content:space-between;gap:8px;align-items:center}
    .lp-inline,.lp-actions{display:flex;flex-wrap:wrap;gap:8px;align-items:end}.lp-space{flex:1}
    .lp-form{display:grid;gap:12px}.lp-field{display:grid;gap:4px;font-weight:500}.lp-form label{display:grid;gap:4px;font-weight:500}
    input,select,textarea{font:inherit;min-height:44px;padding:8px 10px;border:1px solid var(--ds-field);border-radius:8px;background:var(--ds-surface);color:var(--ds-text)}
    button{font:inherit;min-height:44px;padding:8px 14px;border:1px solid var(--ds-field);border-radius:8px;background:var(--ds-surface);color:var(--ds-text);cursor:pointer}
    .lp-primary{background:var(--ds-primary);border-color:var(--ds-primary);color:var(--ds-on-primary);font-weight:600}
    .lp-link{border:0;background:transparent;color:var(--ds-link);text-decoration:underline}
    .lp-check{display:flex!important;gap:8px;align-items:center;font-weight:400!important}.lp-check input{min-height:auto}
    .lp-topic{border:1px solid var(--ds-line);border-radius:8px;padding:8px 12px}.lp-topic legend{font-weight:600;padding:0 4px}
    .lp-table{width:100%;border-collapse:collapse}.lp-table th,.lp-table td{text-align:left;padding:8px;border-bottom:1px solid var(--ds-line);vertical-align:top}
    .lp-table td input{width:5rem}.lp-answer{max-width:28rem;white-space:pre-wrap;overflow-wrap:anywhere}
    .lp-code{font-size:20px;letter-spacing:2px}.lp-alert{padding:10px 12px;border-radius:8px;background:var(--ds-danger-soft);color:var(--ds-danger)}
    .lp-chip{padding:2px 8px;border-radius:999px;font-size:.8125rem;background:var(--ds-success-soft);color:var(--ds-success)}
    .lp-ok{padding:10px 12px;border-radius:8px;background:var(--ds-success-soft);color:var(--ds-success)}`;
