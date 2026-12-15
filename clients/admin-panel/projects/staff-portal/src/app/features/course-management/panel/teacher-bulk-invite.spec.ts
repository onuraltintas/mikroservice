import { classifyTeacherInviteRows } from './sections/teachers.component';

// Bulk teacher invitations from Excel (15.12.2026): the preview the owner sees before sending.
describe('classifyTeacherInviteRows', () => {
  const invitations = [
    { email: 'bekleyen@ornek.com', status: 'Pending' as const },
    { email: 'katildi@ornek.com', status: 'Accepted' as const }
  ];

  it('reads Turkish headers in any order and classifies every row', () => {
    const result = classifyTeacherInviteRows([
      ['E-posta', 'Ad Soyad'],
      ['yeni@ornek.com', 'Yeni Öğretmen'],
      ['BEKLEYEN@ornek.com', 'Bekleyen Öğretmen'],
      ['katildi@ornek.com', 'Katılmış Öğretmen'],
      ['adres-yok', 'Hatalı Satır'],
      ['yeni@ornek.com', 'Tekrar Satırı'],
      ['', '']
    ], invitations);

    expect(result.missingEmailColumn).toBe(false);
    expect(result.rows.map(row => [row.displayName, row.label])).toEqual([
      ['Yeni Öğretmen', 'Gönderilecek'],
      ['Bekleyen Öğretmen', 'Yenilenecek'],
      ['Katılmış Öğretmen', 'Zaten katıldı'],
      ['Hatalı Satır', 'E-posta geçersiz'],
      ['Tekrar Satırı', 'Dosyada tekrar']
    ]);
    expect(result.counts).toEqual({ send: 1, renew: 1, accepted: 1, invalid: 1, duplicate: 1, sendable: 2 });
  });

  it('accepts the template headers and other spellings', () => {
    const result = classifyTeacherInviteRows([['Öğretmen adı', 'e-posta adresi'], ['Ali Veli', 'ali@ornek.com']], []);
    expect(result.rows.map(row => [row.displayName, row.normalizedEmail, row.status])).toEqual([['Ali Veli', 'ali@ornek.com', 'send']]);
  });

  it('reports a missing e-mail column instead of guessing', () => {
    const result = classifyTeacherInviteRows([['ad soyad', 'telefon'], ['Ali Veli', '0532 000 00 00']], []);
    expect(result.missingEmailColumn).toBe(true);
    expect(result.rows).toEqual([]);
  });
});
