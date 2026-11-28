import { SITE_NAME, SITE_ORIGIN } from './seo.service';

/** Questions on the prices page; also published as FAQPage structured data. */
export const PRICING_FAQ = [
  { q: 'Deneme bitince verilerim ne olur?', a: 'Silinmez. Site salt okunur olur; sakinler ödeme yapmaya devam eder. Planı aldığınızda kaldığınız yerden sürer.' },
  { q: 'Kartla ödemelerde para nereye gider?', a: 'Doğrudan sitenin kendi iyzico ya da PayTR hesabına. OnAl parayı tutmaz.' },
  { q: 'Daire sayım artarsa?', a: 'Bir üst plana geçersiniz; fark gün sayısına göre hesaplanır.' },
  { q: 'Eski kayıtlarımı aktarabilir miyim?', a: 'Daire ve sakin listesini Excel\'den, açılış bakiyelerini hesaplardan girersiniz. Kurulumda yardımcı oluyoruz.' }
];

/** The legal texts that exist (prerendered and in sitemap.xml). */
export const LEGAL_DOCUMENTS = ['kvkk', 'gizlilik', 'kullanim', 'cerez'];

/** Descriptions of the legal texts (the page titles come from the documents). */
export const LEGAL_DESCRIPTIONS: Record<string, string> = {
  kvkk: 'OnAl Site Takip KVKK aydınlatma metni: hangi kişisel veriler, hangi amaçla ve hangi hukuki sebeple işlenir; haklarınız ve başvuru yolu.',
  gizlilik: 'OnAl Site Takip gizlilik politikası: verilerin nasıl korunduğu, kimlerle paylaşıldığı ve ne kadar saklandığı.',
  kullanim: 'OnAl Site Takip kullanım koşulları: hizmetin kapsamı, yönetici ve sakin sorumlulukları, ödeme ve deneme süresi.',
  cerez: 'OnAl Site Takip çerez politikası: hangi çerezlerin neden kullanıldığı ve nasıl yönetileceği.'
};

const ORGANIZATION = {
  '@type': 'Organization', '@id': `${SITE_ORIGIN}/#organization`, name: 'OnAl Yazılım', url: SITE_ORIGIN,
  logo: `${SITE_ORIGIN}/brand/onal-site-takip-512.png`, brand: { '@type': 'Brand', name: SITE_NAME }
};

/** Home page: the product as a web application, its publisher and the site. */
export const HOME_JSON_LD = {
  '@context': 'https://schema.org',
  '@graph': [
    ORGANIZATION,
    { '@type': 'WebSite', '@id': `${SITE_ORIGIN}/#website`, url: SITE_ORIGIN, name: SITE_NAME, inLanguage: 'tr-TR', publisher: { '@id': `${SITE_ORIGIN}/#organization` } },
    {
      '@type': 'SoftwareApplication', name: SITE_NAME, url: SITE_ORIGIN, applicationCategory: 'BusinessApplication', operatingSystem: 'Web, Android, iOS',
      inLanguage: 'tr-TR', publisher: { '@id': `${SITE_ORIGIN}/#organization` },
      description: 'Apartman ve site yönetimi yazılımı: aidat, tahsilat, banka ekstresi, kartla ödeme, bildirimler ve denetim raporları.',
      featureList: ['Aidat ve borçlandırma', 'Tahsilat ve makbuz', 'Banka ekstresi eşleştirme', 'Kartla ödeme', 'Duyuru, e-posta, push ve SMS', 'Gecikme tazminatı', 'Denetim raporları ve PDF', 'Mobil uygulama'],
      offers: { '@type': 'Offer', price: '0', priceCurrency: 'TRY', description: '30 gün ücretsiz deneme', url: `${SITE_ORIGIN}/fiyatlar` }
    }
  ]
};

export const PRICING_JSON_LD = {
  '@context': 'https://schema.org',
  '@type': 'FAQPage',
  mainEntity: PRICING_FAQ.map(item => ({ '@type': 'Question', name: item.q, acceptedAnswer: { '@type': 'Answer', text: item.a } }))
};

export const CONTACT_JSON_LD = {
  '@context': 'https://schema.org',
  '@type': 'ContactPage', url: `${SITE_ORIGIN}/iletisim`, name: `İletişim — ${SITE_NAME}`, about: ORGANIZATION
};
