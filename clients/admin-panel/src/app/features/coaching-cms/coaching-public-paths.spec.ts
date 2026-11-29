import { coachingPublicHref, modernCoachingPath } from './coaching-public-paths';

/** 29.11.2026: maxkoç's pages moved from /coaching to the root of maxkoc.com. */
describe('maxkoç addresses', () => {
  it('sends every old /coaching address to its new one and keeps the query', () => {
    const cases: [string, string][] = [
      ['/coaching', '/'], ['/coaching/', '/'], ['/coaching/faq', '/sss'], ['/coaching/blog', '/blog'],
      ['/coaching/blog/lgs-ye-nasil-calisilir', '/blog/lgs-ye-nasil-calisilir'], ['/coaching/iletisim', '/iletisim'],
      ['/coaching/newsletter', '/bulten'], ['/coaching/newsletter/confirm?token=abc', '/bulten/onay?token=abc'],
      ['/coaching/newsletter/unsubscribe?token=abc', '/bulten/ayril?token=abc'], ['/coaching/pages/kurumlar', '/kurumlar'],
      ['/coaching/pages/sikca-sorulan-sorular', '/sss'], ['/coaching/bilinmeyen/adres', '/'], ['/coaching#planlar', '/#planlar'],
      ['https://maxkoc.com/coaching/pages/kurumlar?utm=x', 'https://maxkoc.com/kurumlar?utm=x']
    ];
    for (const [from, to] of cases) expect(modernCoachingPath(from)).toBe(to);
  });

  it('leaves every other address alone', () => {
    for (const url of ['/coaching-portal', '/coaching-portal/today', '/legal/privacy', '/blog', 'https://example.com/coaching', '/coachingx'])
      expect(modernCoachingPath(url)).toBeNull();
    expect(coachingPublicHref('/coaching/pages/nasil-calisir')).toBe('/nasil-calisir');
    expect(coachingPublicHref('https://masterhizliokuma.com')).toBe('https://masterhizliokuma.com');
    expect(coachingPublicHref(null)).toBe('');
  });
});
