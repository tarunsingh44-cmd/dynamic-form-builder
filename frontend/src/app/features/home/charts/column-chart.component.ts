import { Component, computed, input, signal } from '@angular/core';
import { CountItem } from '../../../core/models/dashboard.models';

interface Column {
  item: CountItem;
  x: number;
  y: number;
  height: number;
  labelled: boolean;
}

/**
 * Phase 10 — one series over time, as columns.
 *
 * Follows the house chart rules: one hue, columns no wider than 24px with a rounded
 * data end and a square base on one baseline, hairline gridlines at clean values,
 * values labelled only where they matter (the latest period and the peak), and a
 * tooltip on hover and keyboard focus for every column. The numbers are also in a
 * table behind "Show as table", so nothing depends on hovering.
 */
@Component({
  selector: 'app-column-chart',
  template: `
    <div class="cc" [attr.aria-label]="title()">
      <svg
        class="cc__svg"
        [attr.viewBox]="'0 0 ' + width + ' ' + height"
        role="img"
        [attr.aria-label]="summary()"
      >
        @for (tick of ticks(); track tick.value) {
          <line class="cc__grid" [attr.x1]="padLeft" [attr.x2]="width - 8" [attr.y1]="tick.y" [attr.y2]="tick.y" />
          <text class="cc__tick" [attr.x]="padLeft - 8" [attr.y]="tick.y + 4" text-anchor="end">
            {{ tick.value }}
          </text>
        }
        <line class="cc__base" [attr.x1]="padLeft" [attr.x2]="width - 8" [attr.y1]="baseY" [attr.y2]="baseY" />

        @for (column of columns(); track column.item.key) {
          <g
            class="cc__col"
            [class.cc__col--active]="active()?.item?.key === column.item.key"
            tabindex="0"
            role="img"
            [attr.aria-label]="column.item.label + ': ' + column.item.count"
            (pointerenter)="active.set(column)"
            (pointerleave)="active.set(null)"
            (focus)="active.set(column)"
            (blur)="active.set(null)"
          >
            <!-- Hit target: the whole slot, not only the painted bar. -->
            <rect class="cc__hit" [attr.x]="column.x - slot / 2 + barWidth / 2" [attr.y]="padTop" [attr.width]="slot" [attr.height]="baseY - padTop" />
            @if (column.height > 0) {
              <path class="cc__bar" [attr.d]="barPath(column)" />
            }
            @if (column.labelled) {
              <text class="cc__value" [attr.x]="column.x + barWidth / 2" [attr.y]="column.y - 6" text-anchor="middle">
                {{ column.item.count }}
              </text>
            }
            <text class="cc__label" [attr.x]="column.x + barWidth / 2" [attr.y]="baseY + 18" text-anchor="middle">
              {{ short(column.item.label) }}
            </text>
          </g>
        }
      </svg>

      @if (active(); as column) {
        <div
          class="cc__tip"
          [style.left.%]="((column.x + barWidth / 2) / width) * 100"
          [style.top.%]="(column.y / height) * 100"
        >
          <strong>{{ column.item.count }}</strong>
          <span>{{ column.item.label }}</span>
        </div>
      }

      <details class="cc__table">
        <summary>Show as table</summary>
        <table>
          <thead><tr><th>Month</th><th>{{ valueLabel() }}</th></tr></thead>
          <tbody>
            @for (item of items(); track item.key) {
              <tr><td>{{ item.label }}</td><td>{{ item.count }}</td></tr>
            }
          </tbody>
        </table>
      </details>
    </div>
  `,
  styles: [
    `
      :host {
        display: block;
      }

      .cc {
        position: relative;
      }

      .cc__svg {
        display: block;
        width: 100%;
        height: auto;
        overflow: visible;
      }

      .cc__grid {
        stroke: var(--fe-chart-grid, #e6e9ef);
        stroke-width: 1;
        vector-effect: non-scaling-stroke;
      }

      .cc__base {
        stroke: var(--fe-chart-axis, #c7ccd6);
        stroke-width: 1;
        vector-effect: non-scaling-stroke;
      }

      .cc__tick,
      .cc__label {
        fill: var(--fe-text-muted, #6b7385);
        font-size: 11px;
        font-variant-numeric: tabular-nums;
      }

      .cc__value {
        fill: var(--fe-text-strong, #1b2433);
        font-size: 12px;
        font-weight: 600;
      }

      .cc__bar {
        fill: var(--fe-chart-series, #2a78d6);
        transition: opacity 120ms ease;
      }

      .cc__hit {
        fill: transparent;
      }

      .cc__col {
        cursor: default;
        outline: none;
      }

      .cc__col--active .cc__bar {
        opacity: 0.8;
      }

      .cc__col:focus-visible .cc__hit {
        stroke: var(--mat-sys-primary);
        stroke-width: 1;
      }

      .cc__tip {
        position: absolute;
        transform: translate(-50%, calc(-100% - 10px));
        display: flex;
        flex-direction: column;
        align-items: center;
        gap: 2px;
        padding: 6px 10px;
        border-radius: 8px;
        background: var(--fe-surface, #fff);
        box-shadow: 0 4px 16px rgba(16, 24, 40, 0.14);
        pointer-events: none;
        white-space: nowrap;
        font-size: 12px;

        strong {
          font-size: 14px;
          color: var(--fe-text-strong, #1b2433);
        }

        span {
          color: var(--fe-text-muted, #6b7385);
        }
      }

      .cc__table {
        margin-top: 8px;
        font-size: 12px;
        color: var(--fe-text-muted, #6b7385);

        summary {
          cursor: pointer;
          width: max-content;
        }

        table {
          margin-top: 6px;
          border-collapse: collapse;
        }

        th,
        td {
          padding: 3px 12px 3px 0;
          text-align: left;
          font-variant-numeric: tabular-nums;
        }
      }
    `,
  ],
})
export class ColumnChartComponent {
  readonly items = input.required<CountItem[]>();
  readonly title = input('');
  readonly valueLabel = input('Count');

  protected readonly width = 560;
  protected readonly height = 200;
  protected readonly padLeft = 36;
  protected readonly padTop = 22;
  protected readonly baseY = 172;
  protected readonly barWidth = 24;

  protected readonly active = signal<Column | null>(null);

  protected get slot(): number {
    const count = Math.max(this.items().length, 1);
    return (this.width - this.padLeft - 8) / count;
  }

  /** A clean top value: 1, 2 or 5 times a power of ten, at or above the maximum. */
  private readonly top = computed(() => {
    const max = Math.max(0, ...this.items().map((item) => item.count));

    if (max <= 4) {
      return 4;
    }

    const magnitude = 10 ** Math.floor(Math.log10(max));

    for (const step of [1, 2, 2.5, 5, 10]) {
      if (step * magnitude >= max) {
        return step * magnitude;
      }
    }

    return 10 * magnitude;
  });

  protected readonly ticks = computed(() => {
    const top = this.top();
    const span = this.baseY - this.padTop;

    return [0, top / 2, top].map((value) => ({
      value: Number.isInteger(value) ? value : Number(value.toFixed(1)),
      y: this.baseY - (value / top) * span,
    }));
  });

  protected readonly columns = computed<Column[]>(() => {
    const items = this.items();
    const top = this.top();
    const span = this.baseY - this.padTop;
    const slot = this.slot;
    const peak = Math.max(0, ...items.map((item) => item.count));
    const peakIndex = items.findIndex((item) => item.count === peak);

    return items.map((item, index) => {
      const height = top > 0 ? (item.count / top) * span : 0;

      return {
        item,
        x: this.padLeft + slot * index + (slot - this.barWidth) / 2,
        y: this.baseY - height,
        height,
        // Label the latest period and the peak — not every column.
        labelled: index === items.length - 1 || (index === peakIndex && peak > 0),
      };
    });
  });

  protected readonly summary = computed(
    () =>
      `${this.title()}: ` +
      this.items()
        .map((item) => `${item.label} ${item.count}`)
        .join(', '),
  );

  /** A 4px rounded data end, square at the baseline. */
  protected barPath(column: Column): string {
    const r = Math.min(4, column.height, this.barWidth / 2);
    const x = column.x;
    const y = column.y;
    const w = this.barWidth;
    const base = this.baseY;

    return (
      `M${x},${base} L${x},${y + r} Q${x},${y} ${x + r},${y} ` +
      `L${x + w - r},${y} Q${x + w},${y} ${x + w},${y + r} L${x + w},${base} Z`
    );
  }

  protected short(label: string): string {
    // "Sep 2026" -> "Sep"; the year is in the tooltip and the table.
    return label.split(' ')[0];
  }
}
