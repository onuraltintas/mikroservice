import { HttpErrorResponse } from '@angular/common/http';
import { counterpartText, guardianReadReceipt, messageProblem, messageTime, targetLabel } from './guardian-messages.component';

// 18.12.2026: veli planı Aşama 5 — the guardian's conversations.
describe('guardian messages', () => {
  it('names the institution or the teacher', () => {
    expect(counterpartText({ kind: 'InstitutionGuardian', workspaceName: 'TEST Kurum', teacherName: null })).toBe('TEST Kurum');
    expect(counterpartText({ kind: 'TeacherGuardian', workspaceName: 'TEST Kurum', teacherName: 'TEST Zeynep' })).toBe('TEST Zeynep (öğretmen)');
    expect(targetLabel({ kind: 'InstitutionGuardian', teacherUserId: null, name: 'TEST Kurum' })).toBe('TEST Kurum (kurum)');
    expect(targetLabel({ kind: 'TeacherGuardian', teacherUserId: 't', name: 'TEST Zeynep' })).toBe('TEST Zeynep (öğretmen)');
  });

  it('shows read once the other side opened the conversation after the last own message', () => {
    const messages = [{ id: '1', side: 'Guardian' as const, senderName: 'Ben', mine: true, body: 'a', sentAt: '2026-12-18T09:00:00Z' }];
    expect(guardianReadReceipt({ messages, otherSideReadAt: null })).toBe('Henüz okunmadı');
    expect(guardianReadReceipt({ messages, otherSideReadAt: '2026-12-18T09:00:00Z' })).toBe('Okundu');
    expect(guardianReadReceipt({ messages: [], otherSideReadAt: null })).toBe('');
  });

  it('explains a too long message in Turkish', () => {
    const error = new HttpErrorResponse({ status: 400, error: { code: 'Message.InvalidBody' } });
    expect(messageProblem(error, 'x')).toBe('Mesaj boş olamaz ve en fazla 4000 karakter olabilir.');
  });

  it('writes the time in Turkey', () => {
    expect(messageTime('2026-12-18T11:05:00Z')).toBe('18 Aralık 14:05');
  });
});
