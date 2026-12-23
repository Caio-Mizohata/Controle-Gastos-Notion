import {
  Component,
  computed,
  ElementRef,
  inject,
  input,
  linkedSignal,
  signal,
} from '@angular/core';
import { formatCurrency, formatIsoDate, getWeekday, parseIsoDate } from '../core/format';
import { ChartTooltip, ChartTooltipData } from './chart-tooltip';

export interface CalendarHeatmapDatum {
  readonly date: string;
  readonly totalCents: number;
}

/** Background and text per level; level 0 means no expenses. */
const LEVELS = [
  { background: 'var(--muted)', text: 'var(--foreground)' },
  { background: 'color-mix(in oklab, var(--chart-1) 18%, var(--card))', text: 'var(--foreground)' },
  { background: 'color-mix(in oklab, var(--chart-1) 38%, var(--card))', text: 'var(--foreground)' },
  { background: 'color-mix(in oklab, var(--chart-1) 68%, var(--card))', text: 'var(--card)' },
  { background: 'var(--chart-1)', text: 'var(--card)' },
] as const;

const KEY_OFFSETS: Readonly<Record<string, number>> = {
  ArrowLeft: -1,
  ArrowRight: 1,
  ArrowUp: -7,
  ArrowDown: 7,
};

@Component({
  selector: 'app-calendar-heatmap',
  imports: [ChartTooltip],
  templateUrl: './calendar-heatmap.html',
})
export class CalendarHeatmap {
  readonly data = input.required<readonly CalendarHeatmapDatum[]>();
  readonly ariaLabel = input<string>('Gastos por dia');

  private readonly _host = inject<ElementRef<HTMLElement>>(ElementRef);

  protected readonly weekdays = ['Dom', 'Seg', 'Ter', 'Qua', 'Qui', 'Sex', 'Sáb'];
  protected readonly levels = LEVELS;

  /** Starts at the most expensive day; the only cell reachable with Tab. */
  protected readonly activeIndex = linkedSignal(() => {
    const totals = this.data().map((day) => day.totalCents);
    return Math.max(0, totals.indexOf(Math.max(...totals)));
  });

  protected readonly cells = computed(() => {
    // Quartiles rather than a linear scale: one large bill must not flatten the other days.
    const spent = this.data()
      .map((day) => day.totalCents)
      .filter((cents) => cents > 0)
      .sort((a, b) => a - b);

    return this.data().map((day) => {
      const notAbove = spent.filter((cents) => cents <= day.totalCents).length;
      const level = day.totalCents > 0 ? Math.ceil((notAbove / spent.length) * 4) : 0;
      return {
        date: day.date,
        day: parseIsoDate(day.date).day,
        column: getWeekday(day.date) + 1,
        level: LEVELS[level],
        description: `${formatIsoDate(day.date)}: ${
          day.totalCents > 0 ? formatCurrency(day.totalCents) : 'sem gastos'
        }`,
      };
    });
  });

  protected readonly activeDescription = computed(
    () => this.cells()[this.activeIndex()]?.description ?? '',
  );

  protected readonly tooltip = signal<ChartTooltipData | null>(null);

  protected showTooltip(index: number, cell: HTMLElement, grid: HTMLElement): void {
    this.activeIndex.set(index);
    const { date, totalCents } = this.data()[index];
    this.tooltip.set({
      title: `${this.weekdays[getWeekday(date)]}, ${formatIsoDate(date)}`,
      rows: [{ label: 'Gastos', value: formatCurrency(totalCents) }],
      x: cell.offsetLeft + cell.offsetWidth / 2,
      y: cell.offsetTop,
      containerWidth: grid.offsetWidth,
    });
  }

  protected moveFocus(event: KeyboardEvent): void {
    const next = this.activeIndex() + (KEY_OFFSETS[event.key] ?? 0);
    if (!(event.key in KEY_OFFSETS)) {
      return;
    }
    event.preventDefault();
    if (next >= 0 && next < this.data().length) {
      this.activeIndex.set(next);
      this._host.nativeElement.querySelectorAll<HTMLButtonElement>('button')[next].focus();
    }
  }
}
