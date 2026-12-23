import { Component, computed, ElementRef, input, signal, viewChild } from '@angular/core';
import { formatCurrency } from '../core/format';
import { formatCompactBrl, niceAxisMax, observeWidth } from './chart-utils';

/** Compares two running totals by day. The shorter series simply ends earlier. */
@Component({
  selector: 'app-line-chart',
  templateUrl: './line-chart.html',
})
export class LineChart {
  readonly primary = input.required<readonly number[]>();
  readonly secondary = input<readonly number[]>([]);
  readonly primaryLabel = input.required<string>();
  readonly secondaryLabel = input<string>('');
  readonly ariaLabel = input<string>('Gráfico de linhas');

  private readonly _plotArea = viewChild.required<ElementRef<HTMLElement>>('plotArea');

  protected readonly viewBoxWidth = observeWidth(this._plotArea);
  protected readonly viewBoxHeight = 240;
  protected readonly paddingTop = 16;
  protected readonly paddingRight = 16;
  protected readonly paddingBottom = 32;
  protected readonly paddingLeft = 60;
  protected readonly plotHeight = this.viewBoxHeight - this.paddingTop - this.paddingBottom;

  private readonly _axisMax = computed(() =>
    niceAxisMax(Math.max(0, ...this.primary(), ...this.secondary()) || 100_000),
  );
  private readonly _dayCount = computed(() =>
    Math.max(this.primary().length, this.secondary().length, 2),
  );
  protected readonly dayWidth = computed(
    () => (this.viewBoxWidth() - this.paddingLeft - this.paddingRight) / (this._dayCount() - 1),
  );

  protected readonly hoveredIndex = signal<number | null>(null);

  protected readonly yTicks = computed(() =>
    [1, 0.75, 0.5, 0.25, 0].map((ratio) => {
      const value = this._axisMax() * ratio;
      return { y: this._y(value), label: formatCompactBrl(value) };
    }),
  );

  protected readonly days = computed(() => {
    const width = this.viewBoxWidth();
    return Array.from({ length: this._dayCount() }, (_, index) => {
      const x = this._x(index);
      const primaryValue = this.primary()[index];
      const secondaryValue = this.secondary()[index];
      const flipLeft = x > width * 0.6;
      return {
        day: index + 1,
        x,
        yPrimary: primaryValue === undefined ? null : this._y(primaryValue),
        ySecondary: secondaryValue === undefined ? null : this._y(secondaryValue),
        flipLeft,
        tooltipX: flipLeft ? x - 12 : x + 12,
        showLabel: index === 0 || (index + 1) % 5 === 0,
        primary: this._format(primaryValue),
        secondary: this._format(secondaryValue),
      };
    });
  });

  protected readonly hoveredDay = computed(() => {
    const index = this.hoveredIndex();
    return index === null ? null : (this.days()[index] ?? null);
  });

  protected readonly primaryPath = computed(() => this._path(this.primary()));
  protected readonly secondaryPath = computed(() => this._path(this.secondary()));
  protected readonly primaryTotal = computed(() => formatCurrency(this.primary().at(-1) ?? 0));
  protected readonly secondaryTotal = computed(() => formatCurrency(this.secondary().at(-1) ?? 0));

  protected readonly endPoint = computed(() => {
    const values = this.primary();
    return values.length > 0
      ? { x: this._x(values.length - 1), y: this._y(values[values.length - 1]) }
      : null;
  });

  private _x(index: number): number {
    return this.paddingLeft + this.dayWidth() * index;
  }

  private _y(value: number): number {
    return this.paddingTop + this.plotHeight * (1 - value / this._axisMax());
  }

  private _path(values: readonly number[]): string {
    return values
      .map((value, index) => `${index === 0 ? 'M' : 'L'}${this._x(index)} ${this._y(value)}`)
      .join(' ');
  }

  private _format(value: number | undefined): string {
    return value === undefined ? '—' : formatCurrency(value);
  }
}
