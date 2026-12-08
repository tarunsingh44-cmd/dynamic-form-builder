/**
 * Mirror of Domain/Rules/CodeRules.cs, for live feedback while typing.
 *
 * This is a convenience only: the server normalises and validates again on every
 * write and its answer is the one that counts. If the two ever disagree the user
 * sees a field error from the API rather than a wrong value being saved — but they
 * are kept in step deliberately, and the C# side is covered by the smoke checks.
 */

const MIN_LENGTH = 2;
const MAX_LENGTH = 50;

const SEPARATORS = new Set([' ', '.', '-', '_', '/', '\\']);

/** "  incident type " -> "INCIDENT_TYPE" */
export function normaliseCode(raw: string | null | undefined): string {
  if (!raw) {
    return '';
  }

  let out = '';
  let lastWasSeparator = false;

  for (const character of raw.trim()) {
    if (/[a-zA-Z0-9]/.test(character)) {
      out += character.toUpperCase();
      lastWasSeparator = false;
      continue;
    }

    if (SEPARATORS.has(character) && !lastWasSeparator && out.length > 0) {
      out += '_';
      lastWasSeparator = true;
    }
  }

  while (out.endsWith('_')) {
    out = out.slice(0, -1);
  }

  return out;
}

/** Returns a message when invalid, or null when the code is acceptable. */
export function validateCode(code: string): string | null {
  if (!code) {
    return 'Code is required.';
  }

  if (code.length < MIN_LENGTH) {
    return `Code must be at least ${MIN_LENGTH} characters.`;
  }

  if (code.length > MAX_LENGTH) {
    return `Code must be ${MAX_LENGTH} characters or fewer.`;
  }

  if (!/[a-zA-Z]/.test(code[0])) {
    return 'Code must start with a letter.';
  }

  if (!/^[A-Za-z0-9_]+$/.test(code)) {
    return 'Code may contain only letters, digits and underscores.';
  }

  return null;
}

export function toRouteSegment(code: string): string {
  return code.toLowerCase().replace(/_/g, '-');
}

/** Shared hint text, so every Code field explains itself the same way. */
export const CODE_HINT = 'Upper case, no spaces. Set once — it is never editable afterwards.';
