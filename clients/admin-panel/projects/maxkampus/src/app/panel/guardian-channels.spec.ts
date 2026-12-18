import { HttpErrorResponse } from '@angular/common/http';
import { uploadContentType } from '../core/api';
import { dueText, installmentState, moneyText, paymentMethodText } from './guardian-home.component';
import { fileCheck, fileLabel, messageProblem } from './guardian-messages.component';
import { guardianPreferences, noticeTime } from './guardian-notifications.component';

// 18.12.2026: veli planı Aşama 6 — notices, notification choices, files in messages and the payer's payments.
describe('guardian channels', () => {
  it('shows a guardian only the categories meant for guardians', () => {
    const row = (category: string, audience: string[]) =>
      ({ category, label: category, audience, inApp: true, email: false, pushAvailable: false, push: false });
    const list = [row('CourseMessages', ['Guardian', 'Staff']), row('CourseSubmissions', ['Staff']), row('CourseAbsence', ['Guardian'])];
    expect(guardianPreferences(list).map(item => item.category)).toEqual(['CourseMessages', 'CourseAbsence']);
  });

  it('writes notice times in Turkey time and leaves unknown times empty', () => {
    expect(noticeTime('2026-12-18T11:05:00Z')).toContain('14:05');
    expect(noticeTime(undefined)).toBe('');
  });

  it('checks a file before upload', () => {
    expect(fileCheck({ name: 'karne.PDF', size: 1000 })).toBe('');
    expect(fileCheck({ name: 'foto.jpeg', size: 1000 })).toBe('');
    expect(fileCheck({ name: 'belge.docx', size: 1000 })).toContain('PDF, JPG veya PNG');
    expect(fileCheck({ name: 'buyuk.png', size: 10 * 1024 * 1024 + 1 })).toBe('Dosya en fazla 10 MB olabilir.');
  });

  it('sends the type the server expects even when the browser leaves it empty', () => {
    expect(uploadContentType({ name: 'karne.PDF', type: '' })).toBe('application/pdf');
    expect(uploadContentType({ name: 'foto.jpeg', type: 'image/pjpeg' })).toBe('image/jpeg');
    expect(uploadContentType({ name: 'resim.png', type: '' })).toBe('image/png');
  });

  it('labels a file with its size', () => {
    expect(fileLabel({ fileName: 'a.pdf', sizeBytes: 240 * 1024 })).toBe('a.pdf · 240 KB');
    expect(fileLabel({ fileName: 'b.png', sizeBytes: 100 })).toBe('b.png · 1 KB');
    expect(fileLabel({ fileName: 'c.pdf', sizeBytes: 1.5 * 1024 * 1024 })).toBe('c.pdf · 1,5 MB');
  });

  it('explains file problems in Turkish', () => {
    expect(messageProblem(new HttpErrorResponse({ status: 413 }), 'x')).toBe('Dosya en fazla 10 MB olabilir.');
    expect(messageProblem(new HttpErrorResponse({ status: 400, error: { code: 'Message.UnsupportedFile' } }), 'x')).toContain('PDF, JPG veya PNG');
  });

  it('writes the payer view in Turkish', () => {
    expect(moneyText(1250)).toContain('1.250,00');
    expect(paymentMethodText('Cash')).toBe('Nakit');
    expect(paymentMethodText('BankTransfer')).toBe('Havale / EFT');
    expect(installmentState({ remainingAmount: 0 })).toBe('Ödendi');
    expect(installmentState({ remainingAmount: 500 })).toContain('Kalan');
    expect(dueText('2026-12-18')).toBe('18 Aralık 2026');
  });
});
