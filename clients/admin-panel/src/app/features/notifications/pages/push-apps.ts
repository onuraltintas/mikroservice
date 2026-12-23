import { CommonModule } from '@angular/common';
import { Component, OnInit, inject, signal, ChangeDetectionStrategy } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { ToasterService } from '../../../core/services/toaster.service';
import { NotificationChannelsService, PushApp } from '../../../core/services/notification-channels.service';

/** Known apps offered when the list is empty; any key can be added. */
const SUGGESTED = [{ key: 'site-takip', name: 'OnAl Site Takip' }, { key: 'maxkoc', name: 'maxkoç' }];

@Component({
  selector: 'app-push-apps',
  standalone: true,
  imports: [CommonModule, FormsModule],
  changeDetection: ChangeDetectionStrategy.Eager,
  template: `
    <section class="space-y-6">
      <header class="flex flex-wrap items-start justify-between gap-4">
        <div>
          <h1 class="text-2xl font-bold text-(--ui-text)">Push bildirimleri</h1>
          <p class="mt-1 max-w-3xl text-sm text-(--ui-text-muted)">Her mobil uygulama kendi Firebase projesiyle bildirim alır. Ürünler (Site Takip, Koçluk…) bildirimi
            ortak bildirim servisine bırakır; telefonlar uygulamanın anahtarıyla kaydolur.</p>
        </div>
        @if (apps()?.length) { <button type="button" class="secondary shrink-0" (click)="startNew('', '')">Yeni uygulama</button> }
      </header>

      @if (error()) { <div class="rounded-lg bg-(--ui-danger-soft) p-3 text-(--ui-danger)" role="alert">{{ error() }}</div> }

      @if (apps(); as list) {
        @if (list.length) {
          <div class="ui-table-wrap">
            <table>
              <thead><tr><th scope="col">Uygulama</th><th scope="col">Firebase projesi</th><th scope="col">Kayıtlı telefon</th><th scope="col">Son 7 gün</th><th scope="col">Durum</th>
                <th scope="col" class="relative"><span class="sr-only">İşlem</span></th></tr></thead>
              <tbody>
                @for (a of list; track a.key) {
                  <tr>
                    <td><div class="font-bold">{{ a.name }}</div><div class="text-xs text-(--ui-text-muted)">{{ a.key }}</div></td>
                    <td>{{ a.projectId || '—' }}<div class="text-xs text-(--ui-text-muted) break-all">{{ a.clientEmail || '' }}</div></td>
                    <td>{{ a.activeDevices }}</td>
                    <td>{{ a.sentLast7Days }} gönderildi @if (a.failedLast7Days) { <div class="text-xs text-(--ui-danger)">{{ a.failedLast7Days }} gitmedi</div> }</td>
                    <td><span class="ui-status" [class]="a.enabled ? 'ui-status--success' : 'ui-status--warning'">{{ a.enabled ? 'Açık' : 'Kapalı' }}</span></td>
                    <td class="text-end"><button type="button" class="secondary" [attr.aria-label]="a.name + ' uygulamasını düzenle'" (click)="edit(a)">Düzenle</button></td>
                  </tr>
                }
              </tbody>
            </table>
          </div>
        } @else {
          <div class="ui-card ui-empty-state ui-empty-state--compact">
            <p>Henüz uygulama yok. Bir uygulama ekleyip Firebase anahtarını girin.</p>
            <div class="flex flex-wrap justify-center gap-3">
              @for (s of suggested; track s.key) { <button type="button" class="secondary" (click)="startNew(s.key, s.name)">{{ s.name }} ekle</button> }
              <button type="button" class="secondary" (click)="startNew('', '')">Başka uygulama</button>
            </div>
          </div>
        }
      } @else if (!error()) { <p class="text-sm text-(--ui-text-muted)" role="status">Yükleniyor…</p> }

      @if (editing()) {
        <div class="grid grid-cols-1 lg:grid-cols-2 items-start gap-6">
          <form class="ui-card p-5 space-y-4" (ngSubmit)="save()">
            <h2 class="ui-card-title">{{ isNew() ? 'Yeni uygulama' : name }}</h2>
            <div class="grid grid-cols-1 sm:grid-cols-2 gap-4">
              <label class="block space-y-1"><span class="text-xs font-bold text-(--ui-text-muted)">Anahtar (uygulamadaki ile aynı)</span>
                <input name="key" [(ngModel)]="key" [readonly]="!isNew()" placeholder="site-takip" class="w-full p-2 rounded-lg border" /></label>
              <label class="block space-y-1"><span class="text-xs font-bold text-(--ui-text-muted)">Ad</span>
                <input name="name" [(ngModel)]="name" placeholder="OnAl Site Takip" class="w-full p-2 rounded-lg border" /></label>
            </div>
            <label class="flex items-center gap-2 text-sm font-bold cursor-pointer"><input type="checkbox" name="enabled" [(ngModel)]="enabled" /> Bu uygulamaya push gönder</label>
            <label class="block space-y-1"><span class="text-xs font-bold text-(--ui-text-muted)">Firebase hizmet hesabı JSON'ı (Proje ayarları → Hizmet hesapları → Yeni özel anahtar)</span>
              <textarea name="json" [(ngModel)]="serviceJson" rows="6" class="w-full p-2 rounded-lg border font-mono text-xs"
                [placeholder]="privateKeySet() ? 'Kayıtlı — değiştirmek için yeni JSON yapıştırın' : '{&quot;type&quot;:&quot;service_account&quot;,&quot;project_id&quot;:&quot;…&quot;,…}'"></textarea></label>
            <p class="text-xs text-(--ui-text-muted)">Özel anahtar şifreli saklanır ve bir daha gösterilmez. Boş bırakırsanız kayıtlı anahtar korunur.</p>
            <fieldset class="space-y-2">
              <legend class="text-xs font-bold text-(--ui-text-muted)">En düşük sürüm (isteğe bağlı)</legend>
              <div class="grid grid-cols-1 sm:grid-cols-2 gap-4">
                <label class="block space-y-1"><span class="text-xs text-(--ui-text-muted)">Android</span>
                  <input name="minAndroid" [(ngModel)]="minAndroid" placeholder="1.2.0" class="w-full p-2 rounded-lg border" /></label>
                <label class="block space-y-1"><span class="text-xs text-(--ui-text-muted)">iPhone</span>
                  <input name="minIos" [(ngModel)]="minIos" placeholder="1.2.0" class="w-full p-2 rounded-lg border" /></label>
              </div>
              <p class="text-xs text-(--ui-text-muted)">Daha eski sürümü kullanan kişiden uygulamayı güncellemesi istenir. Yeni sürüm mağazada yayınlanmadan yükseltmeyin.</p>
            </fieldset>
            <div class="ui-actions">
              <button type="button" class="secondary" (click)="editing.set(false)">Vazgeç</button>
              <button type="submit" class="primary" [disabled]="busy() || !key.trim()">Kaydet</button>
            </div>
          </form>
          @if (!isNew()) {
            <form class="ui-card p-5 space-y-3" (ngSubmit)="test()">
              <h2 class="ui-card-title">Deneme bildirimi</h2>
              <p class="text-xs text-(--ui-text-muted)">Boş bırakırsanız bu uygulamada kayıtlı kendi telefonlarınıza gider; isterseniz bir cihaz anahtarı (FCM token) yazın.</p>
              <input name="token" [(ngModel)]="testToken" placeholder="FCM cihaz anahtarı (isteğe bağlı)" class="w-full p-2 rounded-lg border" />
              <div class="ui-actions"><button type="submit" class="secondary" [disabled]="busy()">Gönder</button></div>
            </form>
          }
        </div>
      }
    </section>
  `
})
export class PushAppsComponent implements OnInit {
  private readonly service = inject(NotificationChannelsService);
  private readonly toaster = inject(ToasterService);
  readonly apps = signal<PushApp[] | null>(null);
  readonly editing = signal(false);
  readonly isNew = signal(false);
  readonly privateKeySet = signal(false);
  readonly busy = signal(false);
  readonly error = signal<string | null>(null);
  readonly suggested = SUGGESTED;
  key = ''; name = ''; enabled = false; serviceJson = ''; testToken = ''; minAndroid = ''; minIos = '';

  ngOnInit(): void { this.load(); }

  load(): void { this.service.pushApps().subscribe({ next: a => this.apps.set(a), error: () => this.error.set('Push uygulamaları alınamadı.') }); }

  edit(a: PushApp): void {
    this.key = a.key; this.name = a.name; this.enabled = a.enabled; this.serviceJson = ''; this.testToken = '';
    this.minAndroid = a.minimumAndroidVersion ?? ''; this.minIos = a.minimumIosVersion ?? '';
    this.privateKeySet.set(a.privateKeySet); this.isNew.set(false); this.editing.set(true); this.error.set(null);
  }

  startNew(key: string, name: string): void {
    this.key = key; this.name = name; this.enabled = false; this.minAndroid = ''; this.minIos = ''; this.serviceJson = ''; this.privateKeySet.set(false);
    this.isNew.set(true); this.editing.set(true); this.error.set(null);
  }

  save(): void {
    this.busy.set(true); this.error.set(null);
    this.service.savePushApp(this.key.trim(), { name: this.name.trim(), enabled: this.enabled, serviceAccountJson: this.serviceJson.trim() || null,
      minimumAndroidVersion: this.minAndroid.trim(), minimumIosVersion: this.minIos.trim() }).subscribe({
      next: a => { this.busy.set(false); this.toaster.success(`${a.name} kaydedildi${a.enabled ? ', push açık' : ''}.`); this.edit(a); this.load(); },
      error: e => { this.busy.set(false); this.toaster.error(e?.error?.message ?? 'Kaydedilemedi.'); }
    });
  }

  test(): void {
    this.busy.set(true); this.error.set(null);
    this.service.testPush(this.key, this.testToken.trim() || null).subscribe({
      next: r => { this.busy.set(false); this.toaster.success(`Deneme bildirimi ${r.sent} cihaza gönderildi${r.failed ? `, ${r.failed} cihaza gitmedi` : ''}.`); },
      error: e => { this.busy.set(false); this.toaster.error(e?.error?.message ?? 'Deneme bildirimi gönderilemedi.'); }
    });
  }
}
