import { TestBed } from '@angular/core/testing';
import { provideHttpClient, withXhr } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { provideRouter } from '@angular/router';
import { LandingPage } from './pages/landing.page';
import { siteLink } from './site-api';

const tick = () => new Promise(resolve => setTimeout(resolve, 10));
const entry = (kind: string, title: string, extra: Record<string, unknown> = {}) => ({ id: kind + title, kind, slug: null, title, subtitle: null, body: '',
  highlights: [], icon: null, linkLabel: null, linkUrl: null, secondaryLinkLabel: null, secondaryLinkUrl: null, imageUrl: null, seoTitle: null, seoDescription: null, ...extra });

// 11.12.2026: maxogren.eduivme.com before sign-in; every word from site-service.
describe('maxöğren tanıtım sayfası', () => {
  let http: HttpTestingController;
  beforeEach(() => {
    TestBed.configureTestingModule({ providers: [provideHttpClient(withXhr()), provideHttpClientTesting(), provideRouter([])] });
    http = TestBed.inject(HttpTestingController);
  });
  afterEach(() => http.verify());

  it('shows what the admin published, in its sections', async () => {
    const fixture = TestBed.createComponent(LandingPage);
    fixture.detectChanges();
    http.expectOne('/api/site/sites/maxogren/home').flush({
      site: entry('site', 'maxöğren', { subtitle: 'bir eduivme markası', seoTitle: 'maxöğren: adım adım', seoDescription: 'Açıklama' }),
      hero: entry('hero', 'Her konu, adım adım.', { body: 'Anlatım, etkinlik, test.', linkLabel: 'Hesabını aç', linkUrl: '/kayit', secondaryLinkLabel: 'Giriş yap', secondaryLinkUrl: '/giris' }),
      sections: [entry('section', 'Çalışmanın her adımı', { slug: 'features' }), entry('section', 'İlk konun seni bekliyor', { slug: 'cta', linkLabel: 'Başla', linkUrl: '/kayit' })],
      features: [entry('feature', 'Konu anlatımı', { icon: 'book' }), entry('feature', 'Etkinlikler', { icon: 'bolt' })],
      steps: [entry('step', 'Anlatım'), entry('step', 'Etkinlik')],
      audiences: [entry('audience', 'Öğretmen', { linkLabel: 'Öğretmen girişi', linkUrl: 'https://ogretmen.eduivme.com' })],
      faqs: [entry('faq', 'maxöğren nedir?', { body: 'Bir çalışma platformu.' })],
      menus: [entry('menu', 'Özellikler', { category: 'header', linkUrl: '/#ozellikler' }), entry('menu', 'KVKK', { category: 'footer', linkUrl: '/yasal/kvkk' })]
    });
    await tick(); fixture.detectChanges();
    const el = fixture.nativeElement as HTMLElement;
    expect(el.querySelector('h1')?.textContent).toContain('Her konu, adım adım.');
    expect([...el.querySelectorAll('.lp-feature h3')].map(h => h.textContent)).toEqual(['Konu anlatımı', 'Etkinlikler']);
    expect(el.querySelectorAll('.lp-steps li').length).toBe(2);
    expect(el.querySelector('.lp-audience a')?.getAttribute('href')).toBe('https://ogretmen.eduivme.com');
    expect(el.querySelector('.lp-menu a')?.getAttribute('href')).toBe('#ozellikler');
    expect(el.querySelector('#cta-title')?.textContent).toContain('İlk konun seni bekliyor');
    expect(document.title).toBe('maxöğren: adım adım');
  });

  it('still offers sign-in when the content cannot be read', async () => {
    const fixture = TestBed.createComponent(LandingPage);
    fixture.detectChanges();
    http.expectOne('/api/site/sites/maxogren/home').flush({}, { status: 503, statusText: 'Unavailable' });
    await tick(); fixture.detectChanges();
    const el = fixture.nativeElement as HTMLElement;
    expect(el.querySelector('[role=alert]')?.textContent).toContain('yüklenemedi');
    expect(el.querySelector('a[href="/giris"]')).not.toBeNull();
  });

  it('accepts only site paths, anchors and https links', () => {
    expect(siteLink('/kayit')).toEqual({ kind: 'route', path: '/kayit' });
    expect(siteLink('/#sss')).toEqual({ kind: 'anchor', fragment: 'sss' });
    expect(siteLink('https://eduivme.com')).toEqual({ kind: 'external', href: 'https://eduivme.com' });
    expect(siteLink('javascript:alert(1)')).toBeNull();
    expect(siteLink('//evil.example')).toBeNull();
  });
});
