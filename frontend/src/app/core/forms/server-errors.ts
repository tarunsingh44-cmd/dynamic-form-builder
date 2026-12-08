import { AbstractControl, FormArray, FormGroup, ValidationErrors } from '@angular/forms';

/**
 * Attaches the API's fieldErrors onto the matching reactive-form controls so the
 * message appears under the offending input rather than in a toast.
 *
 * Reused by every form in the app — including the dynamic renderer in Phase 3,
 * where control names come from configuration rather than a hand-written form.
 */
export function applyServerFieldErrors(
  form: FormGroup,
  fieldErrors: Record<string, string[]> | undefined,
): string[] {
  if (!fieldErrors) {
    return [];
  }

  const unmatched: string[] = [];

  for (const [rawKey, messages] of Object.entries(fieldErrors)) {
    if (!messages?.length) {
      continue;
    }

    const control = findControl(form, rawKey);

    if (!control) {
      unmatched.push(...messages);
      continue;
    }

    const existing: ValidationErrors = control.errors ?? {};
    control.setErrors({ ...existing, server: messages });
    control.markAsTouched();
  }

  // Anything that did not map to a control is returned for a form-level banner.
  return unmatched;
}

/**
 * Resolves a server key onto a control, tolerating the casing and path shapes
 * ASP.NET model binding produces ("userName", "UserName", "request.userName",
 * "rows[0].amount").
 */
function findControl(form: FormGroup, rawKey: string): AbstractControl | null {
  const candidates = new Set<string>();

  const normalised = rawKey
    .replace(/^\$\./, '')
    .replace(/^request\./i, '')
    .replace(/\[(\d+)\]/g, '.$1');

  candidates.add(normalised);
  candidates.add(lowerFirst(normalised));
  candidates.add(normalised.split('.').map(lowerFirst).join('.'));

  for (const candidate of candidates) {
    const control = form.get(candidate);
    if (control) {
      return control;
    }
  }

  return null;
}

function lowerFirst(value: string): string {
  return value.length === 0 ? value : value[0].toLowerCase() + value.slice(1);
}

/**
 * Removes messages a previous save attached, everywhere in the tree.
 *
 * Called before each attempt from Phase 7 onwards: without it a field the person
 * has since corrected keeps complaining about the last attempt, and a long form
 * can look permanently broken after one failed submit.
 */
export function clearServerFieldErrors(control: AbstractControl): void {
  if (control.errors?.['server']) {
    const { server, ...rest } = control.errors;
    control.setErrors(Object.keys(rest).length > 0 ? rest : null);
  }

  if (control instanceof FormGroup) {
    Object.values(control.controls).forEach(clearServerFieldErrors);
    return;
  }

  if (control instanceof FormArray) {
    control.controls.forEach(clearServerFieldErrors);
  }
}

/** First message to show for a control, in a stable priority order. */
export function firstErrorMessage(
  control: AbstractControl | null,
  labels: Partial<Record<string, string>> = {},
): string | null {
  if (!control?.errors || (!control.touched && !control.dirty)) {
    return null;
  }

  const errors = control.errors;

  if (errors['server']) {
    const messages = errors['server'] as string[];
    return messages[0];
  }

  if (errors['required']) {
    return labels['required'] ?? 'This field is required.';
  }

  if (errors['minlength']) {
    const requiredLength = errors['minlength'].requiredLength as number;
    return `Enter at least ${requiredLength} characters.`;
  }

  if (errors['maxlength']) {
    const requiredLength = errors['maxlength'].requiredLength as number;
    return `Use at most ${requiredLength} characters.`;
  }

  if (errors['min']) {
    return `Minimum is ${errors['min'].min}.`;
  }

  if (errors['max']) {
    return `Maximum is ${errors['max'].max}.`;
  }

  if (errors['email']) {
    return 'Enter a valid email address.';
  }

  if (errors['pattern']) {
    return labels['pattern'] ?? 'Value is not in the expected format.';
  }

  return labels['default'] ?? 'Value is invalid.';
}
