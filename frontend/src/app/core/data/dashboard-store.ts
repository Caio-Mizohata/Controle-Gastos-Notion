import { httpResource } from '@angular/common/http';
import { computed, inject, linkedSignal, Service } from '@angular/core';
import { Session } from '../auth/session';
import { getLastNPeriods } from '../format';
import { API_BASE_URL } from '../http';
import { Transaction } from '../models';
import { SettingsStore } from './settings-store';

export interface MonthlySeriesPoint {
  readonly start: string;
  readonly end: string;
  readonly label: string;
  readonly shortLabel: string;
  readonly incomeCents: number;
  readonly expenseCents: number;
}

export interface CategoryBreakdownItem {
  readonly categoryId: string;
  readonly categoryName: string;
  readonly totalCents: number;
  readonly percentage: number;
}

export interface DashboardSummary {
  readonly periodLabel: string;
  readonly periodStart: string;
  readonly periodEnd: string;
  readonly balanceCents: number;
  readonly incomeCents: number;
  readonly expenseCents: number;
  readonly sixMonthAverageIncomeCents: number;
  readonly lastSixMonths: readonly MonthlySeriesPoint[];
  readonly expensesByCategory: readonly CategoryBreakdownItem[];
  readonly recentTransactions: readonly Transaction[];
}

const EMPTY_SUMMARY: DashboardSummary = {
  periodLabel: '',
  periodStart: '',
  periodEnd: '',
  balanceCents: 0,
  incomeCents: 0,
  expenseCents: 0,
  sixMonthAverageIncomeCents: 0,
  lastSixMonths: [],
  expensesByCategory: [],
  recentTransactions: [],
};

@Service()
export class DashboardStore {
  private readonly _baseUrl = inject(API_BASE_URL);
  private readonly _session = inject(Session);
  private readonly _settingsStore = inject(SettingsStore);

  /** 0 is the current period; -1 the one before, and so on. Goes back to 0 for another user. */
  private readonly _monthOffset = linkedSignal({
    source: this._session.userId,
    computation: () => 0,
  });

  readonly period = computed(
    () =>
      getLastNPeriods(
        this._settingsStore.referenceDate(),
        1 - this._monthOffset(),
        this._settingsStore.monthStartDay(),
      )[0],
  );
  readonly isCurrentPeriod = computed(() => this._monthOffset() === 0);

  private readonly _resource = httpResource<DashboardSummary>(() => {
    if (!this._session.authenticated()) {
      return undefined;
    }
    const referenceDate = this.isCurrentPeriod()
      ? this._settingsStore.referenceDate()
      : this.period().start;
    const monthStartDay = this._settingsStore.monthStartDay();
    return `${this._baseUrl}/dashboard/summary?referenceDate=${referenceDate}&monthStartDay=${monthStartDay}`;
  });

  readonly summary = computed<DashboardSummary>(() =>
    this._resource.hasValue() ? this._resource.value() : EMPTY_SUMMARY,
  );
  readonly loading = computed(() => this._resource.isLoading());
  readonly error = computed(() => this._resource.error());

  showPreviousPeriod(): void {
    this._monthOffset.update((offset) => offset - 1);
  }

  showNextPeriod(): void {
    this._monthOffset.update((offset) => Math.min(offset + 1, 0));
  }

  reload(): void {
    this._resource.reload();
  }
}
