import { Component, computed, ElementRef, input, signal, viewChild } from '@angular/core';
import { formatCurrency } from '../core/format';
import { ChartTooltip, ChartTooltipData } from './chart-tooltip';
import { formatCompactBrl, niceAxisMax, observeWidth } from './chart-utils';

export interface BarChartDatum {
  readonly label: string;
  readonly primaryCents: number;
  readonly secondaryCents?: number;
}

interface BarLayoutItem {
  readonly label: string;
  readonly labelX: number;
  readonly slotX: number;
  readonly slotWidth: number;
  readonly barWidth: number;
  readonly primaryX: number;
  readonly primaryY: number;
  readonly primaryHeight: number;
  readonly primaryFormatted: string;
  readonly hasSecondary: boolean;
  readonly secondaryX: number;
  readonly secondaryY: number;
  readonly secondaryHeight: number;
  readonly secondaryFormatted: string;
}

@Component({
  selector: 'app-bar-chart',
  imports: [ChartTooltip],
  templateUrl: './bar-chart.html',
})
export class BarChart {
  readonly data = input.required<readonly BarChartDatum[]>();
  readonly primaryLabel = input<string>('Receitas');
  readonly secondaryLabel = input<string>('Despesas');
  readonly ariaLabel = input<string>('Gráfico de barras');
  readonly showLegend = input<boolean>(false);

  private readonly _plotArea = viewChild.required<ElementRef<HTMLElement>>('plotArea');

  protected readonly viewBoxWidth = observeWidth(this._plotArea);
  protected readonly viewBoxHeight = 220;
  protected readonly paddingTop = 16;
  protected readonly paddingRight = 16;
  protected readonly paddingBottom = 32;
  protected readonly paddingLeft = 60;

  private readonly _plotWidth = computed(
    () => this.viewBoxWidth() - this.paddingLeft - this.paddingRight,
  );
  private readonly _plotHeight = this.viewBoxHeight - this.paddingTop - this.paddingBottom;

  protected readonly hoveredIndex = signal<number | null>(null);

  protected readonly tooltip = computed<ChartTooltipData | null>(() => {
    const bar = this.bars()[this.hoveredIndex() ?? -1];
    if (!bar) {
      return null;
    }
    const rows = [
      { label: this.primaryLabel(), value: bar.primaryFormatted, color: 'var(--chart-1)' },
    ];
    if (bar.hasSecondary) {
      rows.push({
        label: this.secondaryLabel(),
        value: bar.secondaryFormatted,
        color: 'var(--chart-3)',
      });
    }
    return {
      title: bar.label,
      rows,
      x: bar.labelX,
      y: this.paddingTop,
      containerWidth: this.viewBoxWidth(),
    };
  });

  protected readonly hasSecondarySeries = computed(() =>
    this.data().some((item) => item.secondaryCents !== undefined),
  );

  private readonly _maxValue = computed(() => {
    let max = 0;
    for (const item of this.data()) {
      max = Math.max(max, item.primaryCents, item.secondaryCents ?? 0);
    }
    return niceAxisMax(max > 0 ? max : 100_000);
  });

  protected readonly yTicks = computed(() => {
    const max = this._maxValue();
    const steps = 4;
    return Array.from({ length: steps + 1 }, (_, index) => {
      const ratio = index / steps;
      const valueCents = Math.round(max * (1 - ratio));
      const y = this.paddingTop + this._plotHeight * ratio;
      return {
        y,
        label: formatCompactBrl(valueCents),
      };
    });
  });

  protected readonly bars = computed<readonly BarLayoutItem[]>(() => {
    const items = this.data();
    if (items.length === 0) {
      return [];
    }

    const max = this._maxValue();
    const hasSecondary = this.hasSecondarySeries();
    const slotWidth = this._plotWidth() / items.length;
    const barWidth = hasSecondary
      ? Math.min(22, Math.max(10, (slotWidth - 20) / 2))
      : Math.min(36, Math.max(16, slotWidth * 0.48));
    const pairGap = 4;

    return items.map((item, index) => {
      const centerX = this.paddingLeft + slotWidth * index + slotWidth / 2;

      const primaryHeight = Math.max(2, (item.primaryCents / max) * this._plotHeight);
      const primaryY = this.paddingTop + this._plotHeight - primaryHeight;

      const secondaryVal = item.secondaryCents ?? 0;
      const secondaryHeight = Math.max(2, (secondaryVal / max) * this._plotHeight);
      const secondaryY = this.paddingTop + this._plotHeight - secondaryHeight;

      const primaryX = hasSecondary ? centerX - barWidth - pairGap / 2 : centerX - barWidth / 2;
      const secondaryX = centerX + pairGap / 2;

      return {
        label: item.label,
        labelX: centerX,
        slotX: centerX - slotWidth / 2,
        slotWidth,
        barWidth,
        primaryX,
        primaryY,
        primaryHeight,
        primaryFormatted: formatCurrency(item.primaryCents),
        hasSecondary,
        secondaryX,
        secondaryY,
        secondaryHeight,
        secondaryFormatted: formatCurrency(secondaryVal),
      };
    });
  });
}
