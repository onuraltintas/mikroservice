import { Component, computed, effect, inject, input } from '@angular/core';
import { RouterLink } from '@angular/router';
import { CompanyService } from '../../core/company.service';
import { LEGAL_DESCRIPTIONS } from '../../core/public-seo';
import { SeoService } from '../../core/seo.service';

interface Doc { title: string; updated: string; sections: { h: string; p: string[] }[] }

// Drafts prepared for OnAl Yazılım; to be reviewed by the company's legal adviser before going live.
const DOCS: Record<string, Doc> = {
  kvkk: {
    title: 'KVKK aydınlatma metni', updated: '28.11.2026', sections: [
      { h: 'Veri sorumlusu', p: ['{legal} ("OnAl"), 6698 sayılı Kişisel Verilerin Korunması Kanunu ("KVKK") kapsamında OnAl Site Takip hizmetini kullanan yöneticilerin ve platform hesabı açan kişilerin verileri için veri sorumlusudur. Site sakinlerinin site yönetimi amacıyla işlenen verileri bakımından veri sorumlusu ilgili apartman/site yönetimidir; OnAl bu verileri yönetim adına veri işleyen olarak işler.'] },
      { h: 'İşlenen veriler', p: ['Kimlik (ad, soyad), iletişim (e-posta, telefon), daire ve oturum bilgileri (blok, daire no, malik/kiracı), finansal kayıtlar (borç, tahsilat, makbuz, havale bildirimi ve dekontu), işlem güvenliği kayıtları (oturum, IP, işlem kayıtları) ve bildirim tercihleri.', 'Kart bilgileri OnAl tarafından işlenmez ve saklanmaz; kartla ödemeler doğrudan sitenin anlaşmalı ödeme kuruluşu (iyzico, PayTR) üzerinden yapılır.'] },
      { h: 'Amaçlar ve hukuki sebepler', p: ['Site yönetiminin yürütülmesi, aidat ve giderlerin tahakkuk ve tahsili, makbuz ve raporların düzenlenmesi, bildirim gönderilmesi (KVKK m.5/2-c sözleşmenin ifası, m.5/2-ç hukuki yükümlülük, m.5/2-f meşru menfaat); KMK ve vergi mevzuatından doğan saklama yükümlülükleri.'] },
      { h: 'Aktarım', p: ['Veriler; barındırma, e-posta ve bildirim altyapısı sağlayıcılarına, ödeme kuruluşlarına ve talep hâlinde yetkili kamu kurumlarına, amaçla sınırlı olarak aktarılabilir. Bir sakin, komşusunun borç bilgisini göremez.'] },
      { h: 'Saklama süresi', p: ['Finansal kayıtlar ilgili mevzuatta öngörülen süre (genel olarak 10 yıl) boyunca saklanır; hesabını kapatan kullanıcının kimlik bilgileri anonimleştirilir, finansal defter bütünlüğü korunur.'] },
      { h: 'Haklarınız', p: ['KVKK m.11 uyarınca verilerinizin işlenip işlenmediğini öğrenme, düzeltilmesini, silinmesini isteme ve itiraz haklarına sahipsiniz. Başvurularınızı {email} adresine iletebilirsiniz.'] }
    ]
  },
  gizlilik: {
    title: 'Gizlilik politikası', updated: '28.11.2026', sections: [
      { h: 'Kapsam', p: ['Bu politika {domain} ve OnAl Site Takip mobil uygulamasında kişisel verilerin nasıl korunduğunu açıklar.'] },
      { h: 'Güvenlik', p: ['Bağlantılar şifrelidir (HTTPS). Ödeme kuruluşu anahtarları şifreli saklanır. Muhasebe kayıtları silinmez; düzeltmeler iptal kaydıyla yapılır ve kim tarafından yapıldığı kaydedilir.'] },
      { h: 'Erişim', p: ['Her kullanıcı yalnız rolünün gerektirdiği bilgiye erişir: sakin kendi dairesini, denetçi raporları, yönetici sitesini görür.'] },
      { h: 'İletişim', p: ['Sorularınız için {email}.'] }
    ]
  },
  kullanim: {
    title: 'Kullanım koşulları', updated: '28.11.2026', sections: [
      { h: 'Taraflar', p: ['Bu koşullar {legal} ile OnAl Site Takip hizmetini kullanan kişiler arasında geçerlidir.'] },
      { h: 'Hizmet', p: ['OnAl Site Takip; borçlandırma, tahsilat kaydı, bildirim ve raporlama araçları sunar. Site yönetimine ilişkin kararlar ve kayıtların doğruluğu site yönetiminin sorumluluğundadır.'] },
      { h: 'Abonelik', p: ['Yeni siteler 30 günlük deneme ile başlar. Abonelik sona erdiğinde site salt okunur olur; veriler silinmez.'] },
      { h: 'Ödemeler', p: ['Kartla ödemeler sitenin kendi ödeme kuruluşu hesabına yapılır; OnAl tahsil edilen paraya aracılık etmez ve parayı tutmaz.'] },
      { h: 'Uyuşmazlık', p: ['Bu koşullardan doğan uyuşmazlıklarda Türkiye Cumhuriyeti hukuku uygulanır.'] }
    ]
  },
  cerez: {
    title: 'Çerez politikası', updated: '28.11.2026', sections: [
      { h: 'Kullandığımız çerezler', p: ['Yalnız hizmetin çalışması için zorunlu çerezler kullanılır: oturumun yenilenmesini sağlayan güvenli (httpOnly) çerez ve tema tercihiniz. Reklam ya da izleme çerezi kullanılmaz.'] }
    ]
  }
};

@Component({
  selector: 'app-legal',
  imports: [RouterLink],
  template: `
    <article class="max-w-3xl mx-auto px-4 py-14 stack page">
      @if (doc(); as d) {
        <h1>{{ d.title }}</h1>
        <p class="muted text-sm">Son güncelleme: {{ d.updated }}</p>
        @for (s of d.sections; track s.h) {
          <section class="stack gap-2 mt-4"><h2>{{ s.h }}</h2>@for (p of s.p; track $index) { <p class="text-2 leading-relaxed">{{ fill(p) }}</p> }</section>
        }
      } @else {
        <h1>Belge bulunamadı</h1><a routerLink="/">Ana sayfa</a>
      }
    </article>
  `
})
export class LegalPage {
  private readonly company = inject(CompanyService);
  private readonly seo = inject(SeoService);
  readonly doc = computed(() => DOCS[this.docId()] ?? null);
  readonly docId = input<string>('', { alias: 'doc' });

  constructor() {
    this.company.load();
    // Moving from one legal text to another reuses this page: title, description and canonical follow the document.
    effect(() => {
      const id = this.docId();
      const doc = this.doc();
      this.seo.set({ title: doc?.title ?? 'Belge bulunamadı', description: doc ? LEGAL_DESCRIPTIONS[id] : null, path: `/yasal/${id}`, index: !!doc });
    });
  }

  fill(p: string): string {
    const c = this.company.info();
    return p.replace('{legal}', c?.legalName ?? 'OnAl Yazılım Otomasyon Eğitim ve Danışmanlık Ltd. Şti.')
      .replace('{email}', c?.email ?? 'info@onalotomasyon.com').replace('{domain}', c?.domain ?? 'onalsitetakip.com');
  }
}
