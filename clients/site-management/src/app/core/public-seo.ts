import { PublicContent } from './content.service';
import { SITE_NAME, SITE_ORIGIN } from './seo.service';

/** The legal texts that exist (prerendered and in sitemap.xml). */
export const LEGAL_DOCUMENTS = ['kvkk', 'gizlilik', 'kullanim', 'cerez'];

const ORGANIZATION = {
  '@type': 'Organization', '@id': `${SITE_ORIGIN}/#organization`, name: 'OnAl Yazılım', url: SITE_ORIGIN,
  logo: `${SITE_ORIGIN}/brand/onal-site-takip-512.png`, brand: { '@type': 'Brand', name: SITE_NAME }
};

/** Home page: the product as a web application, its publisher and the site; the feature list follows the feature cards. */
export function homeJsonLd(c: PublicContent): object {
  return {
    '@context': 'https://schema.org',
    '@graph': [
      ORGANIZATION,
      { '@type': 'WebSite', '@id': `${SITE_ORIGIN}/#website`, url: SITE_ORIGIN, name: SITE_NAME, inLanguage: 'tr-TR', publisher: { '@id': `${SITE_ORIGIN}/#organization` } },
      {
        '@type': 'SoftwareApplication', name: SITE_NAME, url: SITE_ORIGIN, applicationCategory: 'BusinessApplication', operatingSystem: 'Web, Android, iOS',
        inLanguage: 'tr-TR', publisher: { '@id': `${SITE_ORIGIN}/#organization` },
        description: c.seo.home.description,
        featureList: c['home.features'].items.map(f => f.title),
        offers: { '@type': 'Offer', price: '0', priceCurrency: 'TRY', description: '30 gün ücretsiz deneme', url: `${SITE_ORIGIN}/fiyatlar` }
      }
    ]
  };
}

/** The prices page's questions as FAQPage structured data. */
export function pricingJsonLd(c: PublicContent): object {
  return {
    '@context': 'https://schema.org',
    '@type': 'FAQPage',
    mainEntity: c.pricing.faq.map(item => ({ '@type': 'Question', name: item.q, acceptedAnswer: { '@type': 'Answer', text: item.a } }))
  };
}

export function contactJsonLd(c: PublicContent): object {
  return { '@context': 'https://schema.org', '@type': 'ContactPage', url: `${SITE_ORIGIN}/iletisim`, name: c.seo.contact.title, about: ORGANIZATION };
}
