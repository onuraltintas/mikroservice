import { Component, computed, inject, signal, ChangeDetectionStrategy } from '@angular/core';
import { AccountApi, ParentLink, ParentLinkCode, visibleTo } from '../account-api';
import { problem } from '../session';
import { environment } from '../../environments/environment';

const RELATIONSHIPS: Record<string, string> = { Mother: 'Anne', Father: 'Baba', Guardian: 'Vasi', Other: 'Yakın' };
const DAY_MS = 86_400_000;

/**
 * ADR-004 L2.4: Velim. The student gives a parent a one-time code, approves the parent's request, decides whether the
 * parent sees maxöğren and can remove the link. The link is the same one Koçluk and Hızlı Okuma use.
 */
@Component({
  selector: 'mo-parent', standalone: true,
  template: `<h1>Velim</h1>
    <p class="lead">Velin, senin onayınla maxöğren'deki ilerlemeni takip edebilir. Bağlantıyı ve neyi göreceğini sen yönetirsin.</p>
    <p class="ok" role="status" [hidden]="!message()">{{ message() }}</p>
    @if (error()) { <p class="alert" role="alert">{{ error() }}</p> }

    <section class="card" aria-labelledby="sees">
      <h2 id="sees">Velin neleri görür?</h2>
      <ul class="sees">
        <li>Başladığın ve bitirdiğin konuları, çalışma süreni</li>
        <li>Çözdüğün testleri ve başarı oranını</li>
        <li>Öğretmenlerinin verdiği ödevleri ve teslim durumunu</li>
      </ul>
      <p class="muted">Velin hiçbir şeyi değiştiremez, notlarını ve kaydettiklerini göremez.</p>
    </section>

    <section class="card" aria-labelledby="code-title">
      <h2 id="code-title">Bağlantı kodu</h2>
      <p class="muted">Kodu velinle paylaş. Velin kodu veli panelinde girer; gelen isteği burada onaylarsın.</p>
      @if (code(); as issued) {
        <div class="code">
          <span class="muted">Kodun</span>
          <strong class="value" data-testid="parent-code">{{ issued.code }}</strong>
          <span class="muted">{{ until(issued.expiresAt) }} tarihine kadar geçerli, bir kez kullanılabilir.</span>
        </div>
        <p class="share" data-testid="parent-share">{{ shareText() }}</p>
        <button type="button" (click)="copy()">Mesajı kopyala</button>
      }
      <button type="button" [class.primary]="!code()" [disabled]="busy()" (click)="createCode()" data-testid="create-code">
        {{ code() ? 'Yeni kod oluştur' : 'Veli kodu oluştur' }}</button>
    </section>

    <section class="card" aria-labelledby="links-title">
      <h2 id="links-title">Bağlantıların</h2>
      @if (!loaded()) { <p class="muted" role="status">Bağlantıların yükleniyor…</p> }
      <ul class="links">
        @for (link of links(); track link.id) {
          <li>
            <span class="who"><strong>{{ link.parentName }}</strong>
              <span class="muted">{{ relationship(link.relationship) }}, {{ link.status === 'Pending' ? 'onayını bekliyor' : since(link) }}</span></span>
            @if (link.status === 'Verified') {
              <label class="switch">
                <input type="checkbox" role="switch" [checked]="visible(link)" [disabled]="busy()" (change)="toggle(link, $event)"
                  data-testid="learning-visibility">
                <span>maxöğren ilerlememi görsün</span>
              </label>
            }
            <span class="row">
              @if (link.status === 'Pending') { <button type="button" class="primary" [disabled]="busy()" (click)="approve(link)">Onayla</button> }
              <button type="button" [disabled]="busy()" (click)="remove(link)">{{ link.status === 'Pending' ? 'Reddet' : 'Bağlantıyı kaldır' }}</button>
            </span>
          </li>
        } @empty {
          @if (loaded()) { <li class="empty">Henüz veli bağlantın yok. Bir kod oluşturup velinle paylaştığında isteği burada görürsün.</li> }
        }
      </ul>
    </section>`,
  changeDetection: ChangeDetectionStrategy.Eager,
  styles: [`section.card{margin-bottom:16px;display:grid;gap:8px;justify-items:start}.sees{margin:0;padding-left:20px}
    .code{display:grid;gap:4px;padding:14px 16px;border-radius:var(--ds-radius-control);background:var(--ds-soft);width:100%}
    .value{font-size:26px;letter-spacing:2px}.share{overflow-wrap:anywhere;margin:0}
    .links{list-style:none;margin:0;padding:0;width:100%}
    .links li{display:grid;gap:10px;padding:14px 0;border-top:1px solid var(--ds-line)}.links li:first-child{border-top:0}
    .who{display:grid;gap:2px}.switch{display:flex;align-items:center;gap:10px;font-weight:500;cursor:pointer}
    .switch input{appearance:none;width:44px;min-height:0;height:24px;padding:0;border-radius:999px;background:var(--ds-soft);border:1px solid var(--ds-field);position:relative;cursor:pointer;flex:none}
    .switch input::after{content:'';position:absolute;top:2px;left:2px;width:18px;height:18px;border-radius:50%;background:var(--ds-muted);transition:transform .2s ease}
    .switch input:checked{background:var(--ds-primary);border-color:var(--ds-primary)}
    .switch input:checked::after{transform:translateX(20px);background:var(--ds-on-primary)}`]
})
export class ParentPage {
  private readonly api = inject(AccountApi);
  readonly links = signal<ParentLink[]>([]);
  readonly code = signal<ParentLinkCode | null>(null);
  readonly loaded = signal(false);
  readonly busy = signal(false);
  readonly error = signal('');
  readonly message = signal('');
  readonly shareText = computed(() => {
    const issued = this.code();
    if (!issued) return '';
    const days = Math.max(1, Math.ceil((new Date(issued.expiresAt).getTime() - Date.now()) / DAY_MS));
    return `Veli panelinden beni ekle: ${new URL('/auth/register/parent', environment.parentSiteUrl).href}, Kod: ${issued.code} (${days} gün geçerli)`;
  });

  constructor() { this.load(); }

  relationship(value: string): string { return RELATIONSHIPS[value] ?? 'Yakın'; }
  visible(link: ParentLink): boolean { return visibleTo(link, 'Learning'); }
  until(iso: string): string { return new Date(iso).toLocaleString('tr-TR', { dateStyle: 'medium', timeStyle: 'short' }); }
  since(link: ParentLink): string {
    return link.verifiedAt ? `${new Date(link.verifiedAt).toLocaleDateString('tr-TR', { dateStyle: 'medium' })} tarihinden beri bağlı` : 'bağlı';
  }

  createCode(): void {
    this.run(this.api.createParentCode(), code => { this.code.set(code); this.message.set('Kodun hazır. Velinle paylaşabilirsin.'); }, 'Kod oluşturulamadı.');
  }

  approve(link: ParentLink): void {
    this.run(this.api.approveParent(link.id), () => { this.message.set(`${link.parentName} artık velin olarak bağlı.`); this.load(); }, 'İstek onaylanamadı.');
  }

  remove(link: ParentLink): void {
    const pending = link.status === 'Pending';
    if (!globalThis.confirm?.(pending ? `${link.parentName} isteğini reddetmek istiyor musun?` : `${link.parentName} ile bağlantını kaldırmak istiyor musun?`)) return;
    this.run(this.api.removeParent(link.id), () => {
      this.message.set(pending ? 'İstek reddedildi.' : 'Bağlantı kaldırıldı.'); this.links.update(all => all.filter(x => x.id !== link.id));
    }, 'Bağlantı kaldırılamadı.');
  }

  toggle(link: ParentLink, event: Event): void {
    const input = event.target as HTMLInputElement;
    const next = input.checked;
    this.run(this.api.setLearningVisible(link, next), () => {
      this.links.update(all => all.map(x => x.id !== link.id ? x : { ...x, products: [
        ...(x.products ?? []).filter(p => p.product !== 'Learning'), { product: 'Learning', studentHasAccess: true, visibleToParent: next }] }));
      this.message.set(next ? 'Velin maxöğren ilerlemeni görebilir.' : 'Velin maxöğren ilerlemeni artık görmüyor.');
    }, 'Seçimin kaydedilemedi.', () => { input.checked = !next; });
  }

  async copy(): Promise<void> {
    try { await navigator.clipboard.writeText(this.shareText()); this.message.set('Mesaj kopyalandı. Velinle paylaşabilirsin.'); }
    catch { this.error.set('Mesaj kopyalanamadı. Mesajı seçip kendin kopyalayabilirsin.'); }
  }

  private load(): void {
    this.api.parentLinks().subscribe({
      next: links => { this.links.set(links); this.loaded.set(true); },
      error: e => { this.loaded.set(true); this.error.set(problem(e, 'Bağlantıların yüklenemedi.')); }
    });
  }

  private run<T>(request: import('rxjs').Observable<T>, done: (value: T) => void, failure: string, undo?: () => void): void {
    this.busy.set(true); this.error.set(''); this.message.set('');
    request.subscribe({
      next: value => { this.busy.set(false); done(value); },
      error: e => { this.busy.set(false); undo?.(); this.error.set(problem(e, failure)); }
    });
  }
}
