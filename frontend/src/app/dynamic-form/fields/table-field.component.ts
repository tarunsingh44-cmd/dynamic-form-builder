import { NgComponentOutlet } from '@angular/common';
import { Component, computed, inject } from '@angular/core';
import { FormControl, FormGroup, ReactiveFormsModule } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MatIconModule } from '@angular/material/icon';
import { MatTooltipModule } from '@angular/material/tooltip';
import { FormFieldDefinition } from '../../core/models/form-structure.models';
import { ComponentRegistry } from '../component-registry';
import { DynamicContainerFieldBase } from '../dynamic-container-field.base';
import { DynamicFormFactory } from '../dynamic-form.factory';

/**
 * A repeating grid.
 *
 * Every cell is drawn by the SAME registry that draws a top-level field, from the
 * same definition shape, with the same validators. A "Material" dropdown inside a
 * table and a "Department" dropdown on the form are the identical component with a
 * different row behind it — which is why adding a column type is nothing more than
 * letting an existing type through ComponentTypeTraits.CanBeTableColumn.
 *
 * The one thing this component owns that no other field does is the row list: add,
 * remove, and the totals underneath. Everything else it delegates.
 */
@Component({
  selector: 'app-dynamic-table',
  imports: [
    NgComponentOutlet,
    ReactiveFormsModule,
    MatButtonModule,
    MatIconModule,
    MatTooltipModule,
  ],
  template: `
    <div class="dyn-table" [attr.data-field]="field.fieldName">
      <div class="dyn-table__head">
        <span class="dyn-table__label">
          {{ field.label }}@if (field.isRequired) {<span class="dyn-table__star">*</span>}
        </span>

        @if (field.helpText) {
          <span class="dyn-table__help">{{ field.helpText }}</span>
        }
      </div>

      <div class="dyn-table__scroll">
        <table class="dyn-table__grid">
          <thead>
            <tr>
              <th class="dyn-table__index" scope="col">#</th>
              @for (column of columns(); track column.fieldName) {
                <th scope="col" [style.width.%]="columnWidth(column)">
                  {{ column.label }}@if (column.isRequired) {<span class="dyn-table__star">*</span>}
                </th>
              }
              @if (canDelete()) {
                <th class="dyn-table__actions" scope="col"></th>
              }
            </tr>
          </thead>

          <tbody>
            @for (row of rows; track $index) {
              <tr [attr.data-table-row]="$index">
                <td class="dyn-table__index">{{ $index + 1 }}</td>

                @for (column of columns(); track column.fieldName) {
                  <td>
                    <ng-container
                      [ngComponentOutlet]="resolve(column)"
                      [ngComponentOutletInputs]="cellInputs(row, column)"
                    />
                  </td>
                }

                @if (canDelete()) {
                  <td class="dyn-table__actions">
                    <button
                      type="button"
                      mat-icon-button
                      matTooltip="Remove this row"
                      [disabled]="rows.length <= minRows()"
                      (click)="removeRow($index)"
                      [attr.data-remove-row]="$index"
                    >
                      <mat-icon>close</mat-icon>
                    </button>
                  </td>
                }
              </tr>
            }

            @if (rows.length === 0) {
              <tr>
                <td class="dyn-table__empty" [attr.colspan]="columnCount()">
                  No rows yet.
                </td>
              </tr>
            }
          </tbody>

          @if (hasTotals()) {
            <tfoot>
              <tr>
                <td class="dyn-table__index"></td>
                @for (column of columns(); track column.fieldName) {
                  <td class="dyn-table__total">
                    @if (column.table.showTotal) {
                      <span [attr.data-total]="column.fieldName">
                        {{ total(column) }}
                      </span>
                    }
                  </td>
                }
                @if (canDelete()) {
                  <td class="dyn-table__actions"></td>
                }
              </tr>
            </tfoot>
          }
        </table>
      </div>

      <div class="dyn-table__foot">
        @if (canAdd()) {
          <button
            type="button"
            mat-stroked-button
            [disabled]="atMaxRows()"
            [matTooltip]="atMaxRows() ? 'This table is full' : ''"
            (click)="addRow()"
            [attr.data-add-row]="field.fieldName"
          >
            <mat-icon>add</mat-icon>
            {{ field.table.addRowLabel || 'Add a row' }}
          </button>
        }

        <span class="dyn-table__count">
          {{ rows.length }} row{{ rows.length === 1 ? '' : 's' }}
          @if (field.table.maxRows) {
            of {{ field.table.maxRows }}
          }
        </span>
      </div>

      @if (errorMessage(); as message) {
        <p class="dyn-table__error">{{ message }}</p>
      }
    </div>
  `,
  styleUrl: './table-field.component.scss',
})
export class DynamicTableComponent extends DynamicContainerFieldBase {
  private readonly registry = inject(ComponentRegistry);
  private readonly factory = inject(DynamicFormFactory);

  protected readonly columns = computed(() => this.fieldSignal()?.columns ?? []);

  protected readonly canAdd = computed(() => {
    const field = this.fieldSignal();
    return !!field && field.table.allowAddRows !== false && !field.isReadOnly;
  });

  protected readonly canDelete = computed(() => {
    const field = this.fieldSignal();
    return !!field && field.table.allowDeleteRows !== false && !field.isReadOnly;
  });

  protected readonly minRows = computed(() => this.fieldSignal()?.table.minRows ?? 0);

  protected readonly hasTotals = computed(() =>
    this.columns().some((column) => column.table.showTotal),
  );

  protected readonly columnCount = computed(
    () => this.columns().length + 1 + (this.canDelete() ? 1 : 0),
  );

  protected resolve(column: FormFieldDefinition) {
    return this.registry.resolve(column.componentType);
  }

  /**
   * A cell gets exactly what any other field gets: its own definition and its own
   * control. It does not know it is in a table, which is what lets the same eight
   * components serve both places.
   */
  protected cellInputs(row: FormGroup, column: FormFieldDefinition): Record<string, unknown> {
    return {
      field: column,
      control: row.get(column.fieldName) as FormControl,
    };
  }

  /** A column's width as a share of the grid, from its own columnSpan. */
  protected columnWidth(column: FormFieldDefinition): number {
    const spans = this.columns().reduce(
      (total, current) => total + (current.columnSpan || 12),
      0,
    );

    return spans > 0 ? ((column.columnSpan || 12) / spans) * 100 : 100 / this.columns().length;
  }

  protected atMaxRows(): boolean {
    const max = this.fieldSignal()?.table.maxRows;
    return max != null && this.rows.length >= max;
  }

  protected addRow(): void {
    if (this.atMaxRows()) {
      return;
    }

    this.control.push(this.factory.buildTableRow(this.field));
    this.control.markAsDirty();
  }

  protected removeRow(index: number): void {
    if (this.rows.length <= this.minRows()) {
      return;
    }

    this.control.removeAt(index);
    this.control.markAsDirty();
  }

  /**
   * A column total, computed in the browser for the person filling the form in.
   *
   * It is NOT the number that gets stored. Phase 7 recalculates every total
   * server-side at submit, because a total the browser worked out is a total the
   * browser could have been told to lie about.
   */
  protected total(column: FormFieldDefinition): string {
    let sum = 0;

    for (const row of this.rows) {
      const value = Number(row.get(column.fieldName)?.value);

      if (Number.isFinite(value)) {
        sum += value;
      }
    }

    const places = column.componentType === 'decimal' ? (column.validation.decimalPlaces ?? 2) : 0;
    return sum.toFixed(places);
  }
}
