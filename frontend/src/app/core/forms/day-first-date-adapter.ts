import { Injectable } from '@angular/core';
import { NativeDateAdapter } from '@angular/material/core';

/**
 * A date adapter that reads and writes dd/MM/yyyy, everywhere, on every machine.
 *
 * Why this exists at all. Angular Material's NativeDateAdapter formats dates
 * through the browser's Intl, so MAT_DATE_LOCALE does control how a date is
 * DISPLAYED — but its parse() is `new Date(Date.parse(value))`, which ignores the
 * locale entirely and follows the browser's own rules. On a laptop set to en-US
 * that makes "15/06/2026" an invalid date (there is no month 15) and, far worse,
 * makes "06/07/2026" a silently different day from the one the person typed.
 *
 * On a safety form, a date that is quietly wrong by five months is not a cosmetic
 * bug, and a plant floor is exactly where browser locales are least predictable.
 * So the format is fixed by the product rather than by the machine.
 *
 * Deliberately no extra dependency. The moment or date-fns adapters would do this
 * too, but they are another package to ship into an air-gapped plant for something
 * that is thirty lines of arithmetic.
 */
@Injectable()
export class DayFirstDateAdapter extends NativeDateAdapter {
  /** d/M/yyyy, d-M-yyyy and d.M.yyyy, with or without leading zeros. */
  private static readonly PATTERN = /^\s*(\d{1,2})[/\-.](\d{1,2})[/\-.](\d{4})\s*$/;

  override parse(value: unknown): Date | null {
    if (typeof value !== 'string') {
      // A Date already (a default value, or the calendar picker) — let the base
      // adapter deal with it.
      return super.parse(value);
    }

    const match = DayFirstDateAdapter.PATTERN.exec(value);

    if (!match) {
      // Returning an invalid Date rather than null is what tells Material to show
      // "not a valid date" instead of treating the field as empty. An empty field
      // is a different thing from a mistyped one, and only the second is an error.
      return value.trim().length === 0 ? null : new Date(NaN);
    }

    const day = Number(match[1]);
    const month = Number(match[2]);
    const year = Number(match[3]);

    if (month < 1 || month > 12 || day < 1 || day > 31) {
      return new Date(NaN);
    }

    const parsed = this.createDate(year, month - 1, day);

    // Rejects 31/02/2026: createDate would roll it forward to 3 March, and a date
    // that does not exist should be refused, not silently moved.
    return parsed.getDate() === day && parsed.getMonth() === month - 1 ? parsed : new Date(NaN);
  }

  override format(date: Date, displayFormat: Object): string {
    if (!this.isValid(date)) {
      return '';
    }

    // Only the input box is forced to dd/MM/yyyy. The calendar's own headers —
    // month name, year, accessibility labels — stay with the base adapter so the
    // picker still reads naturally.
    if (displayFormat === 'input') {
      const day = `${date.getDate()}`.padStart(2, '0');
      const month = `${date.getMonth() + 1}`.padStart(2, '0');
      return `${day}/${month}/${date.getFullYear()}`;
    }

    return super.format(date, displayFormat);
  }
}

/**
 * The display format the adapter above is paired with. `dateInput: 'input'` is the
 * hook that routes the text box through the branch in format().
 */
export const DAY_FIRST_DATE_FORMATS = {
  parse: { dateInput: 'input' },
  display: {
    dateInput: 'input',
    monthYearLabel: { year: 'numeric', month: 'short' },
    dateA11yLabel: { year: 'numeric', month: 'long', day: 'numeric' },
    monthYearA11yLabel: { year: 'numeric', month: 'long' },
  },
};
