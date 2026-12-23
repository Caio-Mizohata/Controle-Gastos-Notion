import { NgTemplateOutlet } from '@angular/common';
import { Component, computed, inject, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { NgIcon, provideIcons } from '@ng-icons/core';
import { lucidePlus } from '@ng-icons/lucide';
import { toast } from '@spartan-ng/brain/sonner';
import { HlmButtonImports } from '@spartan-ng/helm/button';
import { HlmCardImports } from '@spartan-ng/helm/card';
import { HlmEmptyImports } from '@spartan-ng/helm/empty';
import { HlmSkeletonImports } from '@spartan-ng/helm/skeleton';
import {
  CategoriesStore,
  DashboardStore,
  InsightsStore,
  SettingsStore,
  TransactionsStore,
} from '../../core/data';
import { CurrencyCentsPipe, IsoDatePipe } from '../../core/format';
import { CreateTransactionInput } from '../../core/models';
import {
  BarChart,
  BarChartDatum,
  CalendarHeatmap,
  DonutChart,
  DonutChartDatum,
  LineChart,
  LoadError,
  PageHeader,
  PeriodPicker,
  RankingChart,
  SummaryCard,
  TransactionDialog,
  TransactionsTable,
} from '../../shared';

@Component({
  selector: 'app-dashboard',
  imports: [
    NgTemplateOutlet,
    RouterLink,
    NgIcon,
    HlmButtonImports,
    HlmCardImports,
    HlmEmptyImports,
    HlmSkeletonImports,
    CurrencyCentsPipe,
    IsoDatePipe,
    LoadError,
    PageHeader,
    PeriodPicker,
    SummaryCard,
    BarChart,
    DonutChart,
    LineChart,
    RankingChart,
    CalendarHeatmap,
    TransactionsTable,
    TransactionDialog,
  ],
  providers: [provideIcons({ lucidePlus })],
  templateUrl: './dashboard.html',
})
export class Dashboard {
  protected readonly dashboardStore = inject(DashboardStore);
  protected readonly insightsStore = inject(InsightsStore);
  protected readonly transactionsStore = inject(TransactionsStore);
  protected readonly categoriesStore = inject(CategoriesStore);
  protected readonly settingsStore = inject(SettingsStore);

  protected readonly dialogOpen = signal(false);

  protected readonly activePeriodLabel = computed(() => this.dashboardStore.period().label);

  /** True only until the first data of a period arrives, so saving does not flash skeletons. */
  protected readonly initialLoading = computed(
    () => this.dashboardStore.loading() && !this.dashboardStore.summary().periodStart,
  );

  protected readonly incomeVsExpenseData = computed<readonly BarChartDatum[]>(() =>
    this.dashboardStore.summary().lastSixMonths.map((point) => ({
      label: point.shortLabel,
      primaryCents: point.incomeCents,
      secondaryCents: point.expenseCents,
    })),
  );

  protected readonly incomeTrend = computed(() =>
    this.dashboardStore.summary().lastSixMonths.map((point) => point.incomeCents),
  );
  protected readonly expenseTrend = computed(() =>
    this.dashboardStore.summary().lastSixMonths.map((point) => point.expenseCents),
  );

  protected readonly categoryDonutData = computed<readonly DonutChartDatum[]>(() =>
    this.dashboardStore.summary().expensesByCategory.map((item) => ({
      id: item.categoryId,
      label: item.categoryName,
      valueCents: item.totalCents,
      percentage: item.percentage,
    })),
  );

  protected readonly hasExpenses = computed(() =>
    this.insightsStore.daily().some((day) => day.totalCents > 0),
  );
  protected readonly hasPace = computed(
    () => this.hasExpenses() || (this.insightsStore.previousCumulative().at(-1) ?? 0) > 0,
  );
  protected readonly rankingDescription = computed(() => {
    const previous = this.insightsStore.previousPeriod().label;
    return this.dashboardStore.isCurrentPeriod()
      ? `Variação em relação ao mesmo dia de ${previous}.`
      : `Variação em relação a ${previous}.`;
  });

  protected openCreateDialog(): void {
    this.dialogOpen.set(true);
  }

  protected async handleSaved(event: {
    id?: string;
    payload: CreateTransactionInput;
  }): Promise<void> {
    try {
      await this.transactionsStore.add(event.payload);
      this.dashboardStore.reload();
      toast.success('Movimentação salva.');
    } catch {
      // Error toast is handled by apiErrorInterceptor.
    }
  }
}
