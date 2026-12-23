import { Component, computed, input } from '@angular/core';

export interface ChartTooltipRow {
  readonly label: string;
  readonly value: string;
  readonly color?: string;
}

/** Position in pixels, relative to the closest positioned ancestor of the tooltip. */
export interface ChartTooltipData {
  readonly title: string;
  readonly rows: readonly ChartTooltipRow[];
  readonly x: number;
  readonly y: number;
  readonly containerWidth: number;
}

const GAP = 12;

/**
 * Mini card shown while the pointer is over a chart. Hidden from assistive technology because
 * each chart already exposes the same values as text.
 */
@Component({
  selector: 'app-chart-tooltip',
  templateUrl: './chart-tooltip.html',
  host: {
    'aria-hidden': 'true',
    class:
      'pointer-events-none absolute z-10 rounded-lg border border-border bg-popover px-3 py-2 text-xs text-popover-foreground shadow-md',
    '[style.top.px]': 'data().y',
    '[style.left.px]': 'left()',
    '[style.right.px]': 'right()',
  },
})
export class ChartTooltip {
  readonly data = input.required<ChartTooltipData>();

  /** Opens towards the side with more room, so that it never leaves the chart. */
  private readonly _opensRight = computed(() => this.data().x <= this.data().containerWidth / 2);

  protected readonly left = computed(() => (this._opensRight() ? this.data().x + GAP : null));
  protected readonly right = computed(() =>
    this._opensRight() ? null : this.data().containerWidth - this.data().x + GAP,
  );
}
