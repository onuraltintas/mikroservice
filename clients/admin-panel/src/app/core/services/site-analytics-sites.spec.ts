import { CONSENT_STORAGE_KEY, GA_MEASUREMENT_IDS, measurementIdForHost, pathOf, readConsent, writeConsent } from '../../../../../shared/analytics/site-analytics';
import { MAXKAMPUS_TRACKED_PATH } from '../../../../projects/maxkampus/src/app/analytics';
import { maxogrenAnalyticsConfig } from '../../../../projects/maxogren/src/app/analytics';
import { DEFAULT_SITE_ANALYTICS_CONFIG } from './site-analytics.service';

describe('GA4 per site (18.12.2026)', () => {
  it('gives every public address its own property and nothing elsewhere', () => {
    expect(measurementIdForHost('eduivme.com')).toBe('G-3VSEE4BD1S');
    expect(measurementIdForHost('www.eduivme.com')).toBe('G-3VSEE4BD1S');
    expect(measurementIdForHost('MAXKOC.com.')).toBe('G-N2WRLCDZ57');
    expect(measurementIdForHost('masterhizliokuma.com:443')).toBe('G-DJ9PNDMXL5');
    expect(measurementIdForHost('maxkampus.com')).toBe('G-TJX4H9G45Z');
    expect(measurementIdForHost('maxogren.com')).toBe('G-TLTG3C396R');
    expect(measurementIdForHost('maxogren.eduivme.com')).toBe('G-TLTG3C396R');
    expect(measurementIdForHost('onalsitetakip.com')).toBe('G-GTJQE69B97');
    for (const host of ['admin.eduivme.com', 'veli.maxkoc.com', 'staging.maxkampus.com', 'localhost', '', null, undefined])
      expect(measurementIdForHost(host)).toBeNull();
    expect(new Set(Object.values(GA_MEASUREMENT_IDS)).size).toBe(6);
    expect(Object.keys(GA_MEASUREMENT_IDS)).toHaveLength(7);
  });

  it('keeps the consent record and never sends a query string', () => {
    const store = new Map<string, string>();
    const storage = { getItem: (key: string) => store.get(key) ?? null, setItem: (key: string, value: string) => void store.set(key, value) };
    expect(readConsent(storage)).toBeNull();
    writeConsent(storage, 'denied');
    expect(readConsent(storage)).toBe('denied');
    store.set(CONSENT_STORAGE_KEY, 'bozuk');
    expect(readConsent(storage)).toBeNull();
    expect(pathOf('/davet/abc?token=gizli#x')).toBe('/davet/abc');
  });

  it('measures eduivme and maxkoç public pages only', () => {
    const tracked = DEFAULT_SITE_ANALYTICS_CONFIG.isTracked;
    for (const path of ['/', '/sss', '/blog', '/blog/lgs-rehberi', '/iletisim', '/urunler/maxkoc', '/legal/kvkk', '/auth/register/student', '/ozel-ders'])
      expect(tracked(path), path).toBe(true);
    for (const path of ['/dashboard', '/dashboard/users', '/coaching-portal', '/coaching-portal/plan', '/auth/reset-password', '/other-site', '/staff'])
      expect(tracked(path), path).toBe(false);
  });

  it('measures maxkampüs public pages, never the panel', () => {
    for (const path of ['/', '/fiyatlar', '/ozellikler', '/blog/yeni', '/sayfa/hakkimizda', '/yasal/cookies', '/giris', '/kayit'])
      expect(MAXKAMPUS_TRACKED_PATH.test(path), path).toBe(true);
    for (const path of ['/panel', '/panel/ogrenciler', '/plan', '/davet/KOD1', '/sifre-yenile', '/bulten/onay'])
      expect(MAXKAMPUS_TRACKED_PATH.test(path), path).toBe(false);
  });

  it("measures maxöğren's landing page only for visitors", () => {
    let signedIn = false;
    const config = maxogrenAnalyticsConfig({ signedIn: () => signedIn });
    expect(config.isTracked('/')).toBe(true);
    expect(config.isTracked('/kayit')).toBe(true);
    expect(config.isTracked('/derslerim')).toBe(false);
    signedIn = true;
    expect(config.isTracked('/')).toBe(false);
    expect(config.cookiePolicyLink).toBe('/yasal/cookies');
  });
});
