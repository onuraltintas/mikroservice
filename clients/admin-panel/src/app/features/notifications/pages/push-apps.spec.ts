import { TestBed } from '@angular/core/testing';
import { of } from 'rxjs';
import { vi } from 'vitest';
import { NotificationChannelsService, PushApp } from '../../../core/services/notification-channels.service';
import { ToasterService } from '../../../core/services/toaster.service';
import { PushAppsComponent } from './push-apps';

describe('push apps page', () => {
  const app: PushApp = {
    key: 'site-takip', name: 'OnAl Site Takip', enabled: true, projectId: 'onal-site-takip',
    clientEmail: 'push@onal-site-takip.example.test', privateKeySet: true, activeDevices: 2, sentLast7Days: 5, failedLast7Days: 1
  };

  async function render(apps: PushApp[]) {
    TestBed.configureTestingModule({
      imports: [PushAppsComponent],
      providers: [{ provide: NotificationChannelsService, useValue: { pushApps: () => of(apps) } },
        { provide: ToasterService, useValue: { success: vi.fn(), error: vi.fn() } }]
    });
    const fixture = TestBed.createComponent(PushAppsComponent);
    fixture.detectChanges();
    await fixture.whenStable();
    return { fixture, host: fixture.nativeElement as HTMLElement };
  }
  const button = (host: HTMLElement, text: string) => Array.from(host.querySelectorAll('button')).find(b => b.textContent?.trim() === text)!;

  it('shows the apps in the shared table style', async () => {
    const { host } = await render([app]);
    expect(host.querySelector('.ui-table-wrap > table')).not.toBeNull();
    expect(host.querySelectorAll('tbody tr').length).toBe(1);
    expect(host.querySelector('tbody')?.textContent).toContain('1 gitmedi');
  });

  it('offers the known apps when there is none, and fills the form', async () => {
    const { fixture, host } = await render([]);
    expect(host.querySelector('table')).toBeNull();
    button(host, 'OnAl Site Takip ekle').click();
    fixture.detectChanges();
    await fixture.whenStable();
    expect(host.querySelector<HTMLInputElement>('input[name=key]')?.value).toBe('site-takip');
  });

  it('keeps and sends the minimum versions', async () => {
    const { fixture, host } = await render([{ ...app, minimumAndroidVersion: '1.2.0' }]);
    const save = vi.fn(() => of(app)); (TestBed.inject(NotificationChannelsService) as unknown as { savePushApp: unknown }).savePushApp = save;
    button(host, 'Düzenle').click(); fixture.detectChanges(); await fixture.whenStable();
    expect(host.querySelector<HTMLInputElement>('input[name=minAndroid]')!.value).toBe('1.2.0');
    fixture.componentInstance.save();
    expect(save).toHaveBeenCalledWith('site-takip', expect.objectContaining({ minimumAndroidVersion: '1.2.0', minimumIosVersion: '' }));
  });

  it('never puts the saved private key in the form', async () => {
    const { fixture, host } = await render([app]);
    button(host, 'Düzenle').click();
    fixture.detectChanges();
    await fixture.whenStable();
    const json = host.querySelector<HTMLTextAreaElement>('textarea[name=json]')!;
    expect(json.value).toBe('');
    expect(json.placeholder).toContain('Kayıtlı');
  });
});
