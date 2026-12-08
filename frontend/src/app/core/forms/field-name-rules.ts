/**
 * Mirror of Domain/Rules/FieldNameRules.cs, for live feedback while typing in the
 * builder's properties panel.
 *
 * Convenience only. The server normalises and validates again on every save and its
 * answer is the one that counts; if the two ever disagree the admin sees a field
 * error from the API rather than a wrong value being stored. They are kept in step
 * deliberately, and the C# side is covered by the smoke checks.
 */

const MIN_LENGTH = 2;
const MAX_LENGTH = 64;

/**
 * Reserved because the engine writes these keys into submission data itself from
 * Phase 7. `__proto__` and `constructor` are not paranoia — a submission object is
 * built from author-chosen keys, and those two are a prototype-pollution hole.
 */
const RESERVED = new Set([
  'id',
  'formid',
  'moduleid',
  'status',
  'createdby',
  'createdat',
  'modifiedby',
  'modifiedat',
  'submittedby',
  'submittedat',
  '__proto__',
  'constructor',
  'prototype',
]);

/**
 * "incident date" -> "incidentDate", "Total  Cost" -> "TotalCost".
 *
 * Note it does NOT upper-case, unlike a Code: the author's casing is what ends up
 * in the stored data, and that is what makes a submission readable to whoever opens
 * it six months later.
 */
export function normaliseFieldName(raw: string | null | undefined): string {
  if (!raw) {
    return '';
  }

  let out = '';
  let capitaliseNext = false;

  for (const character of raw.trim()) {
    if (/[a-zA-Z0-9]/.test(character)) {
      out += capitaliseNext ? character.toUpperCase() : character;
      capitaliseNext = false;
      continue;
    }

    if (character === '_' && out.length > 0) {
      out += '_';
      capitaliseNext = false;
      continue;
    }

    // A space or punctuation joins the next word rather than separating it.
    if (out.length > 0) {
      capitaliseNext = true;
    }
  }

  return out;
}

/** Returns a message when invalid, or null when the name is acceptable. */
export function validateFieldName(name: string): string | null {
  if (!name) {
    return 'Field name is required.';
  }

  if (name.length < MIN_LENGTH) {
    return `Field name must be at least ${MIN_LENGTH} characters.`;
  }

  if (name.length > MAX_LENGTH) {
    return `Field name must be ${MAX_LENGTH} characters or fewer.`;
  }

  if (!/[a-zA-Z]/.test(name[0])) {
    return 'Field name must start with a letter.';
  }

  if (!/^[a-zA-Z0-9_]+$/.test(name)) {
    return 'Field name may contain only letters, digits and underscores.';
  }

  if (RESERVED.has(name.toLowerCase())) {
    return `'${name}' is reserved by the engine. Choose another name.`;
  }

  return null;
}

/**
 * Lower-cases the first letter: "Vehicle Number" normalises to "VehicleNumber", and
 * this makes it "vehicleNumber".
 *
 * Only for names the BUILDER derives from a label. A name the admin typed, or one
 * being copied from an existing field, keeps whatever casing it has — the engine's
 * rule is that the author's casing is theirs, and silently re-casing a deliberate
 * "TotalCost" would be the engine overruling them.
 */
export function toCamelCase(name: string): string {
  return name.length > 0 ? name[0].toLowerCase() + name.slice(1) : name;
}

/**
 * Derives a starting field name from a label, then makes it unique against the
 * names already used in this form.
 *
 * "Vehicle Number" with vehicleNumber taken becomes vehicleNumber2, not
 * vehicleNumberCopy — a number reads as "the second one of these", which is what an
 * admin duplicating a field usually means.
 */
export function uniqueFieldName(label: string, taken: Iterable<string>): string {
  const used = new Set([...taken].map((name) => name.toLowerCase()));

  let base = normaliseFieldName(label);

  if (!base || !/[a-zA-Z]/.test(base[0])) {
    base = `field${base}`;
  }

  base = base.slice(0, MAX_LENGTH - 3);

  if (base.length < MIN_LENGTH) {
    base = `${base}field`.slice(0, MAX_LENGTH - 3);
  }

  if (!used.has(base.toLowerCase()) && validateFieldName(base) === null) {
    return base;
  }

  for (let suffix = 2; suffix < 1000; suffix += 1) {
    const candidate = `${base}${suffix}`;

    if (!used.has(candidate.toLowerCase()) && validateFieldName(candidate) === null) {
      return candidate;
    }
  }

  // Unreachable in practice — 998 fields of the same name is not a real form.
  return `${base}${Date.now()}`;
}
