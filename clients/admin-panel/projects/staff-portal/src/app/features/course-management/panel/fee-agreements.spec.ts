import { CourseManagementService } from '../course-management.service';
import { FEE_MODELS, FeeAgreementForm, createFeeAgreementWithInstallments } from './fee-agreements';

// 15.12.2026: OneTime (model 5) fee agreement and single installment creation.
describe('createFeeAgreementWithInstallments (model 5 OneTime)', () => {
  const baseForm = (overrides: Partial<FeeAgreementForm> = {}): FeeAgreementForm => ({
    studentId: 'student-1',
    courseId: 'course-1',
    model: 5,
    amount: 750.456,
    count: 8,
    firstDue: '2026-12-25',
    unit: 1,
    sessions: 8,
    expiresOn: '',
    description: 'Kostüm ve sahne malzemesi',
    ...overrides
  });

  function fakeService() {
    const agreements: unknown[] = [];
    const installments: { agreementId: string; item: { id: string; label: string; amount: number; dueOn: string } }[] = [];
    const service = {
      createFeeAgreement: async (_workspaceId: string, agreement: unknown) => {
        agreements.push(agreement);
        return { id: 'agr-1' };
      },
      createInstallment: async (_workspaceId: string, agreementId: string, item: { id: string; label: string; amount: number; dueOn: string }) => {
        installments.push({ agreementId, item });
        return item;
      }
    } as unknown as CourseManagementService;
    return { service, agreements, installments };
  }

  it('includes OneTime (5) in FEE_MODELS', () => {
    const oneTime = FEE_MODELS.find(item => item.value === 5);
    expect(oneTime?.short).toBe('Tek seferlik');
    expect(oneTime?.label).toBe('Tek seferlik (malzeme, kostüm...)');
  });

  it('opens one installment using the trimmed description and due date', async () => {
    const { service, agreements, installments } = fakeService();
    const opened = await createFeeAgreementWithInstallments(service, 'ws-1', baseForm({ description: '  Kostüm  ' }), '2026-12-15');

    expect(opened).toBe(1);
    expect(agreements).toHaveLength(1);
    expect(agreements[0]).toMatchObject({
      studentId: 'student-1',
      courseId: 'course-1',
      model: 5,
      amount: 750.46,
      billingUnit: null,
      packageSessions: null,
      packageExpiresAt: null
    });
    expect(installments).toHaveLength(1);
    expect(installments[0].agreementId).toBe('agr-1');
    expect(installments[0].item).toMatchObject({
      label: 'Kostüm',
      amount: 750.46,
      dueOn: '2026-12-25'
    });
  });

  it('falls back to default label and today when description and firstDue are blank, and caps label at 120 chars', async () => {
    const blank = fakeService();
    await createFeeAgreementWithInstallments(blank.service, 'ws-1', baseForm({ description: '   ', firstDue: '' }), '2026-12-15');
    expect(blank.installments[0].item).toMatchObject({ label: 'Tek seferlik ücret', dueOn: '2026-12-15' });

    const long = fakeService();
    const text = 'A'.repeat(150);
    await createFeeAgreementWithInstallments(long.service, 'ws-1', baseForm({ description: text }), '2026-12-15');
    expect(long.installments[0].item.label).toHaveLength(120);
    expect(long.installments[0].item.label).toBe('A'.repeat(120));
  });
});
