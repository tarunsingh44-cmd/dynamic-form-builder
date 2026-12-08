import { Component } from '@angular/core';
import { MatIconModule } from '@angular/material/icon';
import { DynamicFieldBase } from '../dynamic-field.base';

/**
 * Shown when a definition names a component type this build does not know about.
 *
 * It exists so a form is never taken down by one unknown field: everything else
 * still renders and stays usable, and the problem names itself on screen instead of
 * appearing as a blank gap or a console error nobody reads.
 */
@Component({
  selector: 'app-unsupported-field',
  imports: [MatIconModule],
  template: `
    <div class="unsupported">
      <mat-icon>help_outline</mat-icon>
      <div>
        <strong>{{ field.label }}</strong>
        <p>
          This version of the app cannot draw a "{{ field.componentType }}" field.
          Its saved answer is left untouched.
        </p>
      </div>
    </div>
  `,
  styles: [
    `
      :host {
        display: block;
        width: 100%;
      }

      .unsupported {
        display: flex;
        gap: 10px;
        padding: 12px 14px;
        border: 1px dashed var(--mat-sys-outline);
        border-radius: 8px;
        background: color-mix(in srgb, var(--mat-sys-on-surface) 4%, transparent);

        mat-icon {
          flex: 0 0 auto;
          opacity: 0.6;
        }

        p {
          margin: 2px 0 0;
          font-size: 13px;
          opacity: 0.75;
        }
      }
    `,
  ],
})
export class UnsupportedFieldComponent extends DynamicFieldBase {}
