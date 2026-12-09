// Kept apart from the service so the app shell does not load the maxöğren panel's code (staff-portal budget).
/** Whether the signed-in staff token may give maxöğren assignments (Permissions.Learning.Teach, or the system admin). */
export function canTeachLearning(token: string): boolean {
  try {
    const binary = atob(token.split('.')[1].replace(/-/g, '+').replace(/_/g, '/'));
    const claims = JSON.parse(new TextDecoder().decode(Uint8Array.from(binary, c => c.charCodeAt(0)))) as Record<string, unknown>;
    const list = (value: unknown) => ([] as unknown[]).concat(value ?? []);
    return list(claims['permission']).includes('Permissions.Learning.Teach') || list(claims['role']).includes('SystemAdmin');
  } catch {
    return false;
  }
}
