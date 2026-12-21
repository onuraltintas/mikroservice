import { PropertyRole as R } from '../core/models';

export interface NavItem { label: string; short?: string; icon: string; link: string; roles?: R[]; module: string; exact?: boolean; badge?: 'notices' }
export interface NavGroup { title: string; items: NavItem[] }

const MB = [R.Manager, R.Board];
const RES = [R.Owner, R.Tenant];

/**
 * The menu; an item shows only for its roles (none = everyone in the site). Auditors see reports only.
 * 07.12.2026: grouped by what the manager is doing (money, the site and its people, reports and settings); a group without
 * a title has no heading, so residents see a short list without any.
 */
export const NAV: NavGroup[] = [
  {
    title: '', items: [
      { label: 'Panel', icon: 'layout-dashboard', link: '/panel', module: 'm-finance', exact: true },
      { label: 'Ödemelerim', short: 'Ödeme', icon: 'wallet', link: '/panel/odemeler', module: 'm-payment', roles: RES },
      { label: 'Duyurular', icon: 'megaphone', link: '/panel/duyurular', module: 'm-announce', roles: [...RES, R.Staff] },
      { label: 'Talepler', icon: 'wrench', link: '/panel/talepler', module: 'm-ticket', roles: [...RES, R.Staff] },
      { label: 'Mevzuat', icon: 'book-open', link: '/panel/mevzuat', module: 'm-report', roles: [...RES, R.Staff] }
    ]
  },
  {
    title: 'Aidat ve ödemeler', items: [
      { label: 'Borçlandırma', short: 'Borçlar', icon: 'receipt-text', link: '/panel/yonetim/borclandirma', module: 'm-finance', roles: MB },
      { label: 'Tahsilat', icon: 'hand-coins', link: '/panel/yonetim/tahsilat', module: 'm-payment', roles: MB },
      { label: 'Daire bakiyeleri', short: 'Bakiye', icon: 'scale', link: '/panel/yonetim/bakiyeler', module: 'm-payment', roles: MB },
      { label: 'Ödeme bildirimleri', short: 'Havaleler', icon: 'bell-ring', link: '/panel/yonetim/odeme-bildirimleri', module: 'm-notice', roles: MB, badge: 'notices' },
      { label: 'Banka ekstresi', icon: 'file-spreadsheet', link: '/panel/yonetim/ekstre', module: 'm-payment', roles: [R.Manager] },
      { label: 'Giderler', icon: 'banknote', link: '/panel/yonetim/giderler', module: 'm-finance', roles: MB },
      { label: 'Ödenecekler', icon: 'calendar-clock', link: '/panel/yonetim/odenecekler', module: 'm-finance', roles: MB }
    ]
  },
  {
    title: 'Site ve sakinler', items: [
      { label: 'Daireler ve sakinler', icon: 'building-complex', link: '/panel/yonetim/yapi', module: 'm-structure', roles: [...MB, R.Staff] },
      { label: 'Üyeler ve davetler', icon: 'users', link: '/panel/yonetim/uyeler', module: 'm-member', roles: [R.Manager] },
      { label: 'Duyurular', icon: 'megaphone', link: '/panel/duyurular', module: 'm-announce', roles: MB },
      { label: 'Genel kurul', icon: 'gavel', link: '/panel/yonetim/genel-kurul', module: 'm-announce', roles: [R.Manager, R.Board, R.Auditor] },
      { label: 'Mesaj gönder', icon: 'send', link: '/panel/yonetim/mesajlar', module: 'm-announce', roles: [R.Manager] },
      { label: 'Talepler', icon: 'wrench', link: '/panel/talepler', module: 'm-ticket', roles: MB }
    ]
  },
  {
    // 15.12.2026 (Faz 5)
    title: 'Site yaşamı', items: [
      { label: 'Ziyaretçiler', icon: 'user-plus', link: '/panel/ziyaretciler', module: 'm-member', roles: [...MB, R.Staff, ...RES] },
      { label: 'Kargolar', icon: 'package', link: '/panel/kargolar', module: 'm-notice', roles: [...MB, R.Staff, ...RES] },
      { label: 'Rezervasyonlar', icon: 'calendar', link: '/panel/rezervasyonlar', module: 'm-structure', roles: [...MB, R.Staff, ...RES] },
      { label: 'Bakım planı', icon: 'wrench', link: '/panel/bakim', module: 'm-structure', roles: [...MB, R.Staff] }
    ]
  },
  {
    title: 'Rapor ve ayarlar', items: [
      { label: 'Raporlar', short: 'Rapor', icon: 'chart-column', link: '/panel/raporlar', module: 'm-report', roles: [...MB, R.Auditor] },
      // 21.12.2026: the condominium law, readable and searchable.
      { label: 'Mevzuat', icon: 'book-open', link: '/panel/mevzuat', module: 'm-report', roles: [...MB, R.Auditor] },
      { label: 'Site ayarları', icon: 'settings', link: '/panel/yonetim/ayarlar', module: 'm-structure', roles: [R.Manager] }
    ]
  }
];
