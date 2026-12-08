import { CdkDrag, CdkDragPreview, CdkDropList } from '@angular/cdk/drag-drop';
import { Component, EventEmitter, Input, Output, computed, inject } from '@angular/core';
import { MatIconModule } from '@angular/material/icon';
import { MatTooltipModule } from '@angular/material/tooltip';
import {
  ComponentDescriptor,
  ComponentRegistry,
  PALETTE_GROUPS,
  PaletteGroup,
} from '../../../../dynamic-form/component-registry';

export const PALETTE_LIST_ID = 'palette';

/**
 * The field types an admin can drag onto the canvas.
 *
 * Every chip here comes from ComponentRegistry — the same map the renderer resolves
 * a component from. There is no list of field types in this file, which is the
 * point: when Phase 5 adds a table type and Phase 6 adds a calculated field, they
 * appear here with no edit to the palette at all.
 */
@Component({
  selector: 'app-field-palette',
  imports: [CdkDropList, CdkDrag, CdkDragPreview, MatIconModule, MatTooltipModule],
  template: `
    <div class="palette">
      <h2 class="palette__title">Fields</h2>
      <p class="palette__hint">Drag one onto a row, or click to add it at the end.</p>

      <div
        class="palette__list"
        cdkDropList
        [id]="listId"
        [cdkDropListData]="descriptors()"
        [cdkDropListConnectedTo]="connectedTo"
        [cdkDropListSortingDisabled]="true"
        [cdkDropListEnterPredicate]="rejectAll"
      >
        @for (group of groups; track group) {
          @if (inGroup(group).length > 0) {
            <h3 class="palette__group">{{ group }}</h3>

            @for (descriptor of inGroup(group); track descriptor.type) {
              <button
                type="button"
                class="palette__chip"
                cdkDrag
                [cdkDragData]="descriptor"
                [matTooltip]="descriptor.hint"
                matTooltipPosition="right"
                (click)="add.emit(descriptor)"
                [attr.data-palette-type]="descriptor.type"
              >
                <mat-icon>{{ descriptor.icon }}</mat-icon>
                <span>{{ descriptor.displayName }}</span>

                <div class="palette__preview" *cdkDragPreview>
                  <mat-icon>{{ descriptor.icon }}</mat-icon>
                  <span>{{ descriptor.displayName }}</span>
                </div>
              </button>
            }
          }
        }
      </div>
    </div>
  `,
  styles: [
    `
      .palette {
        padding: 16px 12px;
      }

      .palette__title {
        margin: 0 0 4px;
        font-size: 15px;
        font-weight: 600;
      }

      .palette__hint {
        margin: 0 0 16px;
        font-size: 12px;
        opacity: 0.7;
        line-height: 1.4;
      }

      .palette__group {
        margin: 16px 0 8px;
        font-size: 11px;
        font-weight: 600;
        letter-spacing: 0.06em;
        text-transform: uppercase;
        opacity: 0.6;
      }

      .palette__group:first-of-type {
        margin-top: 0;
      }

      .palette__chip {
        display: flex;
        align-items: center;
        gap: 10px;
        width: 100%;
        padding: 9px 10px;
        margin-bottom: 6px;
        border: 1px solid var(--mat-sys-outline-variant, rgba(128, 128, 128, 0.35));
        border-radius: 8px;
        background: var(--mat-sys-surface-container-low, transparent);
        color: inherit;
        font: inherit;
        font-size: 13px;
        text-align: left;
        cursor: grab;
      }

      .palette__chip:hover {
        border-color: var(--mat-sys-primary, #3f51b5);
      }

      .palette__chip mat-icon {
        font-size: 19px;
        width: 19px;
        height: 19px;
        opacity: 0.75;
      }

      .palette__preview {
        display: flex;
        align-items: center;
        gap: 10px;
        padding: 9px 12px;
        border-radius: 8px;
        font-size: 13px;
        background: var(--mat-sys-surface-container-high, #fff);
        color: var(--mat-sys-on-surface, #000);
        box-shadow: 0 6px 20px rgba(0, 0, 0, 0.25);
      }

      .cdk-drag-placeholder {
        opacity: 0.35;
      }
    `,
  ],
})
export class FieldPaletteComponent {
  private readonly registry = inject(ComponentRegistry);

  protected readonly listId = PALETTE_LIST_ID;
  protected readonly groups = PALETTE_GROUPS;

  /** Every row drop-list on the canvas, so a chip can be dropped into any of them. */
  @Input({ required: true }) connectedTo: string[] = [];

  /** Click-to-add. Faster than dragging on a long form, and keyboard-reachable. */
  @Output() readonly add = new EventEmitter<ComponentDescriptor>();

  protected readonly descriptors = computed(() => this.registry.palette);

  protected inGroup(group: PaletteGroup): ComponentDescriptor[] {
    return this.descriptors().filter((descriptor) => descriptor.group === group);
  }

  /** Nothing may be dropped back into the palette — it is a source, not a bin. */
  protected readonly rejectAll = () => false;
}
