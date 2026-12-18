import { conversationSide, conversationTitle, messageFileCheck, messageFileLabel, readReceipt, targetText } from './sections/messages.component';

// 18.12.2026: Mesajlar (veli planı Aşama 5) — list lines, who may be written to and the read receipt.
describe('message helpers', () => {
  it('names the guardian, the student and who writes on the institution side', () => {
    expect(conversationTitle({ guardianName: 'TEST Ayşe', studentName: 'TEST Ada' })).toBe('TEST Ayşe · TEST Ada');
    expect(conversationSide({ kind: 'InstitutionGuardian', teacherName: null })).toBe('Kurum adına');
    expect(conversationSide({ kind: 'TeacherGuardian', teacherName: 'TEST Zeynep' })).toBe('Öğretmen: TEST Zeynep');
  });

  it('says when a guardian has no account yet', () => {
    const target = { guardianId: 'g', name: 'TEST Ayşe', relationship: 'Mother', hasAccount: true, asTeacher: true, asInstitution: false };
    expect(targetText(target)).toBe('TEST Ayşe (annesi)');
    expect(targetText({ ...target, hasAccount: false })).toBe('TEST Ayşe (annesi) · hesabı yok, önce davet edin');
  });

  it('shows read only once the other side opened the conversation after the last own message', () => {
    const messages = [
      { id: '1', side: 'Staff' as const, senderName: 'Ben', mine: true, body: 'a', sentAt: '2026-12-18T09:00:00Z' },
      { id: '2', side: 'Guardian' as const, senderName: 'Veli', mine: false, body: 'b', sentAt: '2026-12-18T09:05:00Z' }
    ];
    expect(readReceipt({ messages, otherSideReadAt: null })).toBe('Henüz okunmadı');
    expect(readReceipt({ messages, otherSideReadAt: '2026-12-18T09:01:00Z' })).toBe('Okundu');
    expect(readReceipt({ messages: [messages[1]], otherSideReadAt: null })).toBe('');
  });
});

// 18.12.2026: veli planı Aşama 6 — files in messages.
describe('message files', () => {
  it('accepts PDF, JPG and PNG up to 10 MB', () => {
    expect(messageFileCheck({ name: 'odev.pdf', size: 2000 })).toBe('');
    expect(messageFileCheck({ name: 'foto.JPG', size: 2000 })).toBe('');
    expect(messageFileCheck({ name: 'tablo.xlsx', size: 2000 })).toContain('PDF, JPG veya PNG');
    expect(messageFileCheck({ name: 'buyuk.pdf', size: 10 * 1024 * 1024 + 1 })).toBe('Dosya en fazla 10 MB olabilir.');
  });

  it('labels a file with its size', () => {
    expect(messageFileLabel({ fileName: 'a.pdf', sizeBytes: 3 * 1024 })).toBe('a.pdf · 3 KB');
    expect(messageFileLabel({ fileName: 'b.pdf', sizeBytes: 2 * 1024 * 1024 })).toBe('b.pdf · 2 MB');
  });
});
