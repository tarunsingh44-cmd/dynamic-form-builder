import {
  CdkDrag,
  CdkDragDrop,
  CdkDragHandle,
  CdkDropList,
} from '@angular/cdk/drag-drop';
import { Component, inject } from '@angular/core';
import { MatButtonModule } from '@angular/material/button';
import { MatIconModule } from '@angular/material/icon';
import { MatMenuModule } from '@angular/material/menu';
import { MatTooltipModule } from '@angular/material/tooltip';
import { ComponentDescriptor } from '../../../../dynamic-form/component-registry';
import { BuilderFieldCardComponent } from './builder-field-card.component';
import { BuilderField, BuilderRow, BuilderSection } from './builder.models';
import { BuilderStore } from './builder.store';
import { PALETTE_LIST_ID } from './field-palette.component';

/**
 * The canvas: sections of rows of fields, each level draggable.
 *
 * Three levels of CDK drop lists, connected by EXPLICIT ids rather than by
 * cdkDropListGroup. The group directive connects every list it contains, which
 * across nested levels means a section could be dropped into a row. Naming each
 * list and listing exactly what it accepts is more typing and far less surprising:
 * a field drag highlights only row lists, a row drag only section lists.
 */
@Component({
  selector: 'app-builder-canvas',
  imports: [
    CdkDropList,
    CdkDrag,
    CdkDragHandle,
    MatButtonModule,
    MatIconModule,
    MatMenuModule,
    MatTooltipModule,
    BuilderFieldCardComponent,
  ],
  templateUrl: './builder-canvas.component.html',
  styleUrl: './builder-canvas.component.scss',
})
export class BuilderCanvasComponent {
  protected readonly store = inject(BuilderStore);

  protected readonly sectionsListId = 'sections';

  // -------------------------------------------------------------------- drops

  protected onSectionDrop(event: CdkDragDrop<BuilderSection[]>): void {
    this.store.moveSection(event.previousIndex, event.currentIndex);
  }

  protected onRowDrop(event: CdkDragDrop<BuilderSection>): void {
    this.store.moveRow(
      event.previousContainer.data.uid,
      event.container.data.uid,
      event.previousIndex,
      event.currentIndex,
    );
  }

  /**
   * One handler for both cases, because CDK gives them to us through the same
   * event: a chip coming from the palette creates a field, anything else moves one.
   */
  protected onFieldDrop(event: CdkDragDrop<BuilderRow>): void {
    if (event.previousContainer.id === PALETTE_LIST_ID) {
      this.store.insertField(
        event.container.data.uid,
        event.item.data as ComponentDescriptor,
        event.currentIndex,
      );
      return;
    }

    this.store.moveField(
      event.previousContainer.data.uid,
      event.container.data.uid,
      event.previousIndex,
      event.currentIndex,
    );
  }

  // ------------------------------------------------------------------ helpers

  /** Every row list, plus the palette, so a field can come from any of them. */
  protected fieldSources(): string[] {
    return [PALETTE_LIST_ID, ...this.store.rowListIds()];
  }

  /**
   * How wide a card is drawn. The canvas honours columnSpan out of a 12-column
   * grid, so the admin is arranging the layout an employee will actually see rather
   * than a stack of equal boxes that rearranges itself on save.
   */
  protected spanStyle(span: number): Record<string, string> {
    const clamped = Math.min(12, Math.max(1, span || 12));
    return { 'flex-basis': `calc(${(clamped / 12) * 100}% - 12px)` };
  }

  /**
   * A table card stays highlighted while one of its columns is being edited. The
   * column is not on the canvas — the only way to reach one is through its table —
   * so without this the selection appears to vanish the moment you open a column.
   */
  protected isFieldSelected(field: BuilderField): boolean {
    const selected = this.store.selectedFieldUid();

    return (
      selected === field.uid || field.columns.some((column) => column.uid === selected)
    );
  }

  protected rowIsEmpty(row: BuilderRow): boolean {
    return row.fields.length === 0;
  }

  protected usedColumns(row: BuilderRow): number {
    return row.fields.reduce((total, field) => total + (field.columnSpan || 12), 0);
  }
}
