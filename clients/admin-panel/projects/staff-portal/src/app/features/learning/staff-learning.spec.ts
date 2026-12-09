import { canTeachLearning } from './staff-learning.service';

const encode = (value: unknown) => btoa(JSON.stringify(value)).replace(/\+/g, '-').replace(/\//g, '_').replace(/=+$/, '');
const token = (claims: Record<string, unknown>) => `${encode({ alg: 'HS256' })}.${encode(claims)}.sig`;

describe('maxöğren in the staff portal', () => {
  it('shows the assignments to staff who may teach in maxöğren', () => {
    expect(canTeachLearning(token({ permission: ['Permissions.Coaching.View', 'Permissions.Learning.Teach'] }))).toBe(true);
    expect(canTeachLearning(token({ permission: 'Permissions.Learning.Teach' }))).toBe(true);
    expect(canTeachLearning(token({ role: 'SystemAdmin' }))).toBe(true);
    expect(canTeachLearning(token({ permission: ['Permissions.Coaching.View'] }))).toBe(false);
    expect(canTeachLearning('')).toBe(false);
  });
});
