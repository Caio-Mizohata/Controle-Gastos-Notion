import { httpResource } from '@angular/common/http';
import { computed, inject, Service } from '@angular/core';
import { firstValueFrom } from 'rxjs';
import { Session } from '../auth/session';
import { isDateInPeriod, PeriodRange } from '../format';
import { API_BASE_URL, ApiClient } from '../http';
import { Category, CreateTransactionInput, Transaction } from '../models';
import { CategoriesStore } from './categories-store';
import { SettingsStore } from './settings-store';

export interface MonthlyTotalsPoint {
  readonly period: PeriodRange;
  readonly incomeCents: number;
  readonly expenseCents: number;
}

export interface CategorySpendingItem {
  readonly category: Category;
  readonly totalCents: number;
  readonly percentage: number;
}

@Service()
export class TransactionsStore {
  private readonly _baseUrl = inject(API_BASE_URL);
  private readonly _session = inject(Session);
  private readonly _api = inject(ApiClient);
  private readonly _settingsStore = inject(SettingsStore);
  private readonly _categoriesStore = inject(CategoriesStore);

  private readonly _resource = httpResource<Transaction[]>(() =>
    this._session.authenticated() ? `${this._baseUrl}/transactions` : undefined,
  );

  readonly loading = computed(() => this._resource.isLoading());
  readonly error = computed(() => this._resource.error());

  readonly transactions = computed<readonly Transaction[]>(() => {
    const items = this._resource.hasValue() ? this._resource.value() : [];
    return [...items].sort((a, b) => b.date.localeCompare(a.date));
  });

  readonly currentPeriodTransactions = computed(() => {
    const period = this._settingsStore.currentPeriod();
    return this.transactions().filter((tx) => isDateInPeriod(tx.date, period));
  });

  readonly currentPeriodIncomeCents = computed(() =>
    this.currentPeriodTransactions()
      .filter((tx) => tx.type === 'income')
      .reduce((sum, tx) => sum + tx.amountCents, 0),
  );

  readonly currentPeriodExpenseCents = computed(() =>
    this.currentPeriodTransactions()
      .filter((tx) => tx.type === 'expense')
      .reduce((sum, tx) => sum + tx.amountCents, 0),
  );

  readonly currentPeriodBalanceCents = computed(
    () => this.currentPeriodIncomeCents() - this.currentPeriodExpenseCents(),
  );

  readonly lastSixMonthsSeries = computed<readonly MonthlyTotalsPoint[]>(() => {
    const periods = this._settingsStore.lastSixPeriods();
    const allTransactions = this.transactions();

    return periods.map((period) => {
      let incomeCents = 0;
      let expenseCents = 0;

      for (const tx of allTransactions) {
        if (!isDateInPeriod(tx.date, period)) {
          continue;
        }
        if (tx.type === 'income') {
          incomeCents += tx.amountCents;
        } else {
          expenseCents += tx.amountCents;
        }
      }

      return { period, incomeCents, expenseCents };
    });
  });

  readonly sixMonthAverageIncomeCents = computed(() => {
    const series = this.lastSixMonthsSeries();
    if (series.length === 0) {
      return 0;
    }
    const totalIncome = series.reduce((sum, point) => sum + point.incomeCents, 0);
    return Math.round(totalIncome / series.length);
  });

  readonly currentPeriodExpensesByCategory = computed<readonly CategorySpendingItem[]>(() => {
    const totalExpense = this.currentPeriodExpenseCents();
    const categoryMap = this._categoriesStore.categoryById();
    const totals = new Map<string, number>();

    for (const tx of this.currentPeriodTransactions()) {
      if (tx.type !== 'expense') {
        continue;
      }
      totals.set(tx.categoryId, (totals.get(tx.categoryId) ?? 0) + tx.amountCents);
    }

    const items: CategorySpendingItem[] = [];
    for (const [categoryId, totalCents] of totals.entries()) {
      const category = categoryMap.get(categoryId);
      if (!category) {
        continue;
      }
      const percentage = totalExpense > 0 ? Math.round((totalCents / totalExpense) * 1000) / 10 : 0;
      items.push({ category, totalCents, percentage });
    }

    return items.sort((a, b) => b.totalCents - a.totalCents);
  });

  readonly topExpenseCategory = computed<CategorySpendingItem | null>(
    () => this.currentPeriodExpensesByCategory()[0] ?? null,
  );

  readonly recentTransactions = computed(() => this.currentPeriodTransactions().slice(0, 5));

  reload(): void {
    this._resource.reload();
  }

  async add(input: CreateTransactionInput): Promise<Transaction> {
    const created = await firstValueFrom(
      this._api.createTransaction({
        ...input,
        title: input.title.trim(),
        amountCents: Math.abs(Math.round(input.amountCents)),
      }),
    );
    const current = this._resource.hasValue() ? this._resource.value() : [];
    this._resource.set([created, ...current]);
    return created;
  }

  async update(id: string, input: CreateTransactionInput): Promise<Transaction> {
    const updated = await firstValueFrom(
      this._api.updateTransaction(id, {
        ...input,
        title: input.title.trim(),
        amountCents: Math.abs(Math.round(input.amountCents)),
      }),
    );
    const current = this._resource.hasValue() ? this._resource.value() : [];
    this._resource.set(current.map((item) => (item.id === id ? updated : item)));
    if (current.find((item) => item.id === id)?.categoryId !== updated.categoryId) {
      this._categoriesStore.reload();
    }
    return updated;
  }

  async remove(id: string): Promise<void> {
    await firstValueFrom(this._api.deleteTransaction(id));
    const current = this._resource.hasValue() ? this._resource.value() : [];
    this._resource.set(current.filter((item) => item.id !== id));
    // A category that is not saved only exists while some entry uses it.
    this._categoriesStore.reload();
  }
}
