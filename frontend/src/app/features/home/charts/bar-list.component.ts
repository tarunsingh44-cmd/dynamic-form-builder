import { Component, computed, input } from '@angular/core';
import { CountItem } from '../../../core/models/dashboard.models';

/**
 * Phase 10 — a ranked list of horizontal bars: modules, forms, statuses.
 *
 * One hue for every bar (the categories have no order of their own, so a darker
 * bar would only repeat what its length already says), the value at the tip in
 * text ink, the name above in text ink. Plain HTML rather than SVG, so long names
 * wrap instead of being clipped. Every value is written out, so there is nothing
 * to hover for.
 */
@Component({
  selector: 'app-bar-list',
  template: `
    @if (items().length === 0) {
      <p class="bl__empty">{{ empty() }}</p>
    } @else {
      <ol class="bl" [attr.aria-label]="title()">
        @for (row of rows(); track row.item.key) {
          <li class="bl__row" [attr.data-bar]="row.item.label">
            <span class="bl__name">{{ row.item.label }}</span>
            <span class="bl__track">
              <span class="bl__bar" [style.width.%]="row.percent"></span>
              <span class="bl__value">{{ row.item.count }}</span>
            </span>
          </li>
        }
      </ol>
    }
  `,
  styles: [
    `
      :host {
        display: block;
      }

      .bl {
        list-style: none;
        margin: 0;
        padding: 0;
        display: grid;
        gap: 10px;
      }

      .bl__row {
        display: grid;
        gap: 4px;
      }

      .bl__name {
        font-size: 13px;
        color: var(--fe-text, #3a4254);
        line-height: 1.3;
      }

      .bl__track {
        display: flex;
        align-items: center;
        gap: 8px;
      }

      .bl__bar {
        display: block;
        height: 12px;
        min-width: 3px;
        border-radius: 0 4px 4px 0;
        background: var(--fe-chart-series, #2a78d6);
      }

      .bl__value {
        font-size: 12px;
        font-weight: 600;
        color: var(--fe-text-strong, #1b2433);
        font-variant-numeric: tabular-nums;
      }

      .bl__empty {
        margin: 8px 0;
        font-size: 13px;
        color: var(--fe-text-muted, #6b7385);
      }
    `,
  ],
})
export class BarListComponent {
  readonly items = input.required<CountItem[]>();
  readonly title = input('');
  readonly empty = input('Nothing to show yet.');

  /** Past this many rows the tail folds into one "Other" row, never an endless list. */
  readonly limit = input(6);

  /** Ranked by count, unless the categories have an order of their own (statuses). */
  readonly ranked = input(true);

  protected readonly rows = computed(() => {
    const all = this.ranked()
      ? [...this.items()].sort((a, b) => b.count - a.count)
      : [...this.items()];
    const limit = Math.max(2, this.limit());

    const items =
      all.length <= limit
        ? all
        : [
            ...all.slice(0, limit - 1),
            {
              key: '__other',
              label: `Other (${all.length - limit + 1})`,
              count: all.slice(limit - 1).reduce((sum, item) => sum + item.count, 0),
            },
          ];

    const max = Math.max(1, ...items.map((item) => item.count));

    // The widest bar leaves room for its value at the tip.
    return items.map((item) => ({ item, percent: (item.count / max) * 85 }));
  });
}
