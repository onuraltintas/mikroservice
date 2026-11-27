import { PropertyRole as R } from '../core/models';

export interface NavItem { label: string; short?: string; icon: string; link: string; roles?: R[]; module: string; exact?: boolean; badge?: 'notices' }
export interface NavGroup { title: string; items: NavItem[] }

const MB = [R.Manager, R.Board];
const RES = [R.Owner, R.Tenant];

/** The menu; an item shows only for its roles (none = everyone in the site). Auditors see reports only. */
export const NAV: NavGroup[] = [
  {
    title: 'Genel', items: [
      { label: 'Panel', icon: 'layout-dashboard', link: '/panel', module: 'm-finance', exact: true },
      { label: 'Ödemelerim', short: 'Ödeme', icon: 'wallet', link: '/panel/odemeler', module: 'm-payment', roles: RES },
      { label: 'Duyurular', icon: 'megaphone', link: '/panel/duyurular', module: 'm-announce', roles: [...MB, ...RES, R.Staff] },
      { label: 'Talepler', icon: 'wrench', link: '/panel/talepler', module: 'm-ticket', roles: [...MB, ...RES, R.Staff] }
    ]
  },
  {
    title: 'Yönetim', items: [
      { label: 'Borçlandırma', short: 'Borçlar', icon: 'receipt-text', link: '/panel/yonetim/borclandirma', module: 'm-finance', roles: MB },
      { label: 'Tahsilat', icon: 'hand-coins', link: '/panel/yonetim/tahsilat', module: 'm-payment', roles: MB },
      { label: 'Ödeme bildirimleri', short: 'Havaleler', icon: 'bell-ring', link: '/panel/yonetim/odeme-bildirimleri', module: 'm-notice', roles: MB, badge: 'notices' },
      { label: 'Banka ekstresi', icon: 'file-spreadsheet', link: '/panel/yonetim/ekstre', module: 'm-payment', roles: [R.Manager] },
      { label: 'Giderler', icon: 'banknote', link: '/panel/yonetim/giderler', module: 'm-finance', roles: MB },
      { label: 'Bloklar ve daireler', icon: 'building-complex', link: '/panel/yonetim/yapi', module: 'm-structure', roles: [...MB, R.Staff] },
      { label: 'Üyeler ve davetler', icon: 'users', link: '/panel/yonetim/uyeler', module: 'm-member', roles: [R.Manager] },
      { label: 'Mesaj gönder', icon: 'send', link: '/panel/yonetim/mesajlar', module: 'm-announce', roles: [R.Manager] },
      { label: 'Raporlar', short: 'Rapor', icon: 'chart-column', link: '/panel/raporlar', module: 'm-report', roles: [...MB, R.Auditor] },
      { label: 'Site ayarları', icon: 'settings', link: '/panel/yonetim/ayarlar', module: 'm-structure', roles: [R.Manager] }
    ]
  }
];
