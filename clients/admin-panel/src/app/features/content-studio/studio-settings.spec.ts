import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { StudioSettingsComponent } from './studio-settings';

describe('StudioSettingsComponent', () => {
  it('shows the four-eyes rule and turns self-approval on', () => {
    TestBed.configureTestingModule({ imports: [StudioSettingsComponent], providers: [provideHttpClient(), provideHttpClientTesting()] });
    const fixture = TestBed.createComponent(StudioSettingsComponent);
    const http = TestBed.inject(HttpTestingController);
    fixture.detectChanges();
    http.expectOne(r => r.url.endsWith('/content/v1/settings') && r.method === 'GET').flush({ allowSelfApproval: false, forcedByServer: false, updatedAt: null });
    fixture.detectChanges();
    const el: HTMLElement = fixture.nativeElement;
    expect(el.querySelector('summary')!.textContent).toContain('Dört göz');
    const box = el.querySelector<HTMLInputElement>('input[role=switch]')!;
    expect(box.checked).toBe(true);

    box.checked = false; box.dispatchEvent(new Event('change'));
    const put = http.expectOne(r => r.url.endsWith('/content/v1/settings') && r.method === 'PUT');
    expect(put.request.body).toEqual({ allowSelfApproval: true });
    put.flush({ allowSelfApproval: true, forcedByServer: false, updatedAt: '2026-12-11T08:00:00Z' });
    fixture.detectChanges();
    expect(el.querySelector('summary')!.textContent).toContain('Aynı kişi onaylayabilir');
    http.verify();
  });

  it('cannot turn the rule back on while the server forces self-approval', () => {
    TestBed.configureTestingModule({ imports: [StudioSettingsComponent], providers: [provideHttpClient(), provideHttpClientTesting()] });
    const fixture = TestBed.createComponent(StudioSettingsComponent);
    fixture.detectChanges();
    TestBed.inject(HttpTestingController).expectOne(r => r.url.endsWith('/content/v1/settings')).flush({ allowSelfApproval: true, forcedByServer: true, updatedAt: null });
    fixture.detectChanges();
    expect((fixture.nativeElement as HTMLElement).querySelector<HTMLInputElement>('input[role=switch]')!.disabled).toBe(true);
  });
});
