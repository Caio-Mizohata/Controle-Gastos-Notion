import { Component, computed, ElementRef, input, signal, viewChild } from '@angular/core';
import { HlmEmptyImports } from '@spartan-ng/helm/empty';
import { formatCurrency } from '../core/format';
import { ChartTooltip, ChartTooltipData } from './chart-tooltip';

export interface DonutChartDatum {
  readonly id: string;
  readonly label: string;
  readonly valueCents: number;
  readonly percentage: number;
}

interface DonutSegment {
  readonly id: string;
  readonly label: string;
  readonly color: string;
  readonly dashArray: string;
  readonly dashOffset: number;
  /** Where the slice ends, as a fraction of the whole ring. */
  readonly endFraction: number;
  readonly formattedValue: string;
  readonly formattedPct: string;
}

const CHART_PALETTE = [
  'var(--chart-1)',
  'var(--chart-5)',
  'var(--chart-2)',
  'var(--chart-3)',
  'var(--chart-4)',
] as const;

/** Keeps one shade per slice: whatever does not fit in the palette is summed into "Outras". */
function groupSmallest(items: readonly DonutChartDatum[]): readonly DonutChartDatum[] {
  if (items.length <= CHART_PALETTE.length) {
    return items;
  }

  const sorted = [...items].sort((a, b) => b.valueCents - a.valueCents);
  const visible = sorted.slice(0, CHART_PALETTE.length - 1);
  const rest = sorted.slice(CHART_PALETTE.length - 1);

  return [
    ...visible,
    {
      id: 'outras',
      label: `Outras (${rest.length})`,
      valueCents: rest.reduce((sum, item) => sum + item.valueCents, 0),
      percentage: rest.reduce((sum, item) => sum + item.percentage, 0),
    },
  ];
}

@Component({
  selector: 'app-donut-chart',
  imports: [HlmEmptyImports, ChartTooltip],
  templateUrl: './donut-chart.html',
})
export class DonutChart {
  readonly data = input.required<readonly DonutChartDatum[]>();
  readonly ariaLabel = input<string>('Distribuição de despesas por categoria');

  protected readonly radius = 66;
  protected readonly strokeWidth = 22;
  private readonly _circumference = 2 * Math.PI * this.radius;

  private readonly _container = viewChild<ElementRef<HTMLElement>>('container');
  private readonly _pointer = signal<{
    readonly id: string;
    readonly x: number;
    readonly y: number;
    readonly containerWidth: number;
  } | null>(null);

  protected readonly hoveredId = computed(() => this._pointer()?.id ?? null);

  protected readonly tooltip = computed<ChartTooltipData | null>(() => {
    const pointer = this._pointer();
    const segment = this.segments().find((item) => item.id === pointer?.id);
    return pointer && segment
      ? {
          title: segment.label,
          rows: [
            { label: 'Total', value: segment.formattedValue, color: segment.color },
            { label: 'Participação', value: segment.formattedPct },
          ],
          x: pointer.x,
          y: pointer.y,
          containerWidth: pointer.containerWidth,
        }
      : null;
  });

  protected readonly totalCents = computed(() =>
    this.data().reduce((sum, item) => sum + item.valueCents, 0),
  );

  protected readonly totalFormatted = computed(() => formatCurrency(this.totalCents()));

  protected readonly segments = computed<readonly DonutSegment[]>(() => {
    const items = groupSmallest(this.data());
    const total = this.totalCents();
    if (items.length === 0 || total <= 0) {
      return [];
    }

    let accumulated = 0;

    return items.map((item, index) => {
      const fraction = item.valueCents / total;
      const segmentLength = fraction * this._circumference;
      const dashOffset = -accumulated;
      accumulated += segmentLength;

      return {
        id: item.id,
        label: item.label,
        color: CHART_PALETTE[index],
        dashArray: `${segmentLength} ${this._circumference - segmentLength}`,
        dashOffset,
        endFraction: accumulated / this._circumference,
        formattedValue: formatCurrency(item.valueCents),
        formattedPct: `${item.percentage.toFixed(1).replace('.', ',')}%`,
      };
    });
  });

  /** Finds the slice from the pointer angle, clockwise from the top of the ring. */
  protected trackPointer(event: MouseEvent, ring: Element): void {
    const container = this._container()?.nativeElement.getBoundingClientRect();
    if (!container) {
      return;
    }
    const box = ring.getBoundingClientRect();
    const scale = 180 / box.width;
    const dx = (event.clientX - box.left - box.width / 2) * scale;
    const dy = (event.clientY - box.top - box.height / 2) * scale;
    const isOnRing = Math.abs(Math.hypot(dx, dy) - this.radius) <= this.strokeWidth / 2;
    const fraction = (Math.atan2(dx, -dy) / (2 * Math.PI) + 1) % 1;
    const segment = this.segments().find((item) => fraction <= item.endFraction);

    this._pointer.set(
      isOnRing && segment
        ? {
            id: segment.id,
            x: event.clientX - container.left,
            y: event.clientY - container.top,
            containerWidth: container.width,
          }
        : null,
    );
  }

  protected clearPointer(): void {
    this._pointer.set(null);
  }
}
