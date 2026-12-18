import { announcementParagraphs, audienceSummary, deliverySummary } from './sections/announcements.component';
import { PanelAnnouncement, PanelAnnouncementAudience } from './panel-api.service';

// 18.12.2026: Duyurular — the e-mail paragraphs, who it reaches and how the sending went.
describe('announcement helpers', () => {
  const audience = (values: Partial<PanelAnnouncementAudience>): PanelAnnouncementAudience => ({
    studentCount: 0, reachableStudentCount: 0, noAddressStudentCount: 0, mutedStudentCount: 0, addressCount: 0,
    consentConfirmed: true, dailyLimit: 10, ...values
  });
  const sent = (values: Partial<PanelAnnouncement>): PanelAnnouncement => ({
    id: 'a', title: 'Veli toplantısı', body: 'Metin', target: 'Group', targetId: 'g', targetName: '8-A', audience: 'Guardians',
    sentByMe: true, sentAt: '2026-12-18T09:00:00Z', studentCount: 4, pendingCount: 0, sentCount: 0, skippedCount: 0,
    recipientCount: 0, failedRecipientCount: 0, ...values
  });

  it('splits paragraphs on blank lines like the server and keeps single line breaks', () => {
    expect(announcementParagraphs('  İlk\r\nikinci satır\r\n\r\n\r\n  Son.  ')).toEqual(['İlk\nikinci satır', 'Son.']);
    expect(announcementParagraphs('   ')).toEqual([]);
  });

  it('says how many students and addresses it reaches, never the addresses', () => {
    expect(audienceSummary(audience({}))).toBe('Bu seçimde aktif öğrenci yok.');
    expect(audienceSummary(audience({ studentCount: 4, reachableStudentCount: 2, noAddressStudentCount: 1, mutedStudentCount: 1, addressCount: 3 })))
      .toBe('4 öğrenciden 2 öğrenciye ulaşır, 3 e-posta adresi. 1 öğrencinin bu alıcılar için kayıtlı e-postası yok. 1 öğrenci için e-postalar kapalı.');
  });

  it('describes the sending state of a sent announcement', () => {
    expect(deliverySummary(sent({ pendingCount: 4 }))).toBe('4 öğrenci için sırada.');
    expect(deliverySummary(sent({ sentCount: 3, recipientCount: 5, failedRecipientCount: 1, skippedCount: 1 })))
      .toBe('5 adrese gönderildi, 1 adrese ulaşmadı, 1 öğrenci için gönderilmedi.');
    expect(deliverySummary(sent({}))).toBe('Gönderim bekleniyor.');
  });
});
