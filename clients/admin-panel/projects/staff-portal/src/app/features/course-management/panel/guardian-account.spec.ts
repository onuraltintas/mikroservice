import { guardianAccountText } from './sections/students.component';
import { PROBLEM_TEXTS } from './problem-codes';
import { AUDIT_LABELS } from './audit-labels';

// Veli planı Aşama 3 (18.12.2026): the line under a guardian and the texts of the new answers.
describe('guardian accounts in the staff panel', () => {
  it('says whether the guardian opened an account or the invitation waits', () => {
    expect(guardianAccountText({ account: 'Linked' })).toBe('Hesabı bağlı');
    expect(guardianAccountText({ account: 'Invited', invitationExpiresAt: '2026-12-25T09:00:00Z' })).toContain('25 Aralık 2026');
    expect(guardianAccountText({ account: 'Expired' })).toBe('Hesap davetinin süresi doldu');
    expect(guardianAccountText({ account: 'None' })).toBe('');
    expect(guardianAccountText({})).toBe('');
  });

  it('has Turkish text for every new answer and log entry', () => {
    for (const code of ['Guardian.AlreadyLinked', 'Guardian.NoEmail', 'Guardian.NoStudent', 'Guardian.EmailOptedOut', 'GuardianInvitation.InvalidInput'])
      expect(PROBLEM_TEXTS[code]).toBeTruthy();
    for (const action of ['GuardianInvitation.Sent', 'GuardianInvitation.Accepted', 'GuardianInvitation.Cancelled', 'GuardianAccount.Unlinked'])
      expect(AUDIT_LABELS[action]).toBeTruthy();
  });
});
