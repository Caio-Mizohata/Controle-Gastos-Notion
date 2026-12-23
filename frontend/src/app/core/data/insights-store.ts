import { computed, inject, Service } from '@angular/core';
import { getLastNPeriods } from '../format';
import { CategoriesStore } from './categories-store';
import { DashboardStore } from './dashboard-store';
import { cumulativeExpenses, dailyExpenses, expensesByCategory, largestExpenses } from './insights';
import { SettingsStore } from './settings-store';
import { TransactionsStore } from './transactions-store';

/** Expense charts of the "Visão geral" page, for the period displayed by `DashboardStore`. */
@Service()
export class InsightsStore {
  private readonly _settingsStore = inject(SettingsStore);
  private readonly _dashboardStore = inject(DashboardStore);
  private readonly _transactionsStore = inject(TransactionsStore);
  private readonly _categoriesStore = inject(CategoriesStore);

  private readonly _transactions = this._transactionsStore.transactions;
  private readonly _period = this._dashboardStore.period;

  readonly previousPeriod = computed(
    () => getLastNPeriods(this._period().start, 2, this._settingsStore.monthStartDay())[0],
  );

  /** Last day with known expenses: today in the current period, the period end otherwise. */
  private readonly _until = computed(() =>
    this._dashboardStore.isCurrentPeriod()
      ? this._settingsStore.referenceDate()
      : this._period().end,
  );

  /** Categories are required too: without them every expense would be "Sem categoria". */
  readonly loading = computed(
    () => this._transactionsStore.loading() || this._categoriesStore.loading(),
  );
  readonly error = computed(() => this._transactionsStore.error() ?? this._categoriesStore.error());

  readonly cumulative = computed(() =>
    cumulativeExpenses(this._transactions(), this._period(), this._until()),
  );
  readonly previousCumulative = computed(() =>
    cumulativeExpenses(this._transactions(), this.previousPeriod()),
  );

  readonly categories = computed(() =>
    expensesByCategory(
      this._transactions(),
      this._period(),
      this.previousPeriod(),
      this._categoriesStore.categoryById(),
      this._until(),
    ),
  );

  readonly daily = computed(() => dailyExpenses(this._transactions(), this._period()));

  readonly largest = computed(() => largestExpenses(this._transactions(), this._period()));

  reload(): void {
    this._transactionsStore.reload();
    this._categoriesStore.reload();
  }
}
