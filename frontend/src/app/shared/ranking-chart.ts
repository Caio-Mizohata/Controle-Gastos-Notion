import { Component, computed, input, signal } from '@angular/core';
import { HlmButtonImports } from '@spartan-ng/helm/button';
import { formatCurrency } from '../core/format';
import { formatSignedCurrency } from './chart-utils';

export interface RankingChartDatum {
  readonly id: string;
  readonly label: string;
  readonly totalCents: number;
  readonly percentage: number;
  readonly changeCents: number;
  readonly isNew: boolean;
}

const COLLAPSED_COUNT = 8;

@Component({
  selector: 'app-ranking-chart',
  imports: [HlmButtonImports],
  templateUrl: './ranking-chart.html',
})
export class RankingChart {
  readonly data = input.required<readonly RankingChartDatum[]>();
  readonly ariaLabel = input<string>('Ranking de despesas por categoria');

  protected readonly expanded = signal(false);
  protected readonly canExpand = computed(() => this.data().length > COLLAPSED_COUNT);

  protected readonly rows = computed(() => {
    const items = this.data();
    const max = Math.max(1, ...items.map((item) => item.totalCents));
    const visible = this.expanded() ? items : items.slice(0, COLLAPSED_COUNT);

    return visible.map((item) => ({
      id: item.id,
      label: item.label,
      width: (item.totalCents / max) * 100,
      total: formatCurrency(item.totalCents),
      percentage: `${item.percentage.toFixed(1).replace('.', ',')}%`,
      change: this._describeChange(item),
    }));
  });

  protected toggle(): void {
    this.expanded.update((value) => !value);
  }

  private _describeChange(item: RankingChartDatum): string {
    if (item.isNew) {
      return 'novo';
    }
    return item.changeCents === 0 ? 'sem variação' : formatSignedCurrency(item.changeCents);
  }
}
