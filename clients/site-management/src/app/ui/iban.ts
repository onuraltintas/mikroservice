/** Turkish IBAN check (TR + 24 digits, mod 97). */
export function validIban(raw: string | null | undefined): boolean {
  const iban = (raw ?? '').replace(/\s/g, '').toUpperCase();
  if (!/^TR\d{24}$/.test(iban)) return false;
  const moved = iban.slice(4) + iban.slice(0, 4);
  const digits = moved.replace(/[A-Z]/g, c => String(c.charCodeAt(0) - 55));
  let rem = 0;
  for (const ch of digits) rem = (rem * 10 + Number(ch)) % 97;
  return rem === 1;
}

export function formatIban(raw: string | null | undefined): string {
  return (raw ?? '').replace(/\s/g, '').toUpperCase().replace(/(.{4})/g, '$1 ').trim();
}
