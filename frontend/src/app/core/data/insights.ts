import { isDateInPeriod, listPeriodDays, PeriodRange } from '../format';
import { Category, Transaction } from '../models';

export interface DailyTotal {
  readonly date: string;
  readonly totalCents: number;
}

export interface CategoryInsight {
  readonly id: string;
  readonly label: string;
  /** Total of the whole period. */
  readonly totalCents: number;
  readonly percentage: number;
  /** Difference to the previous period, both measured up to the same day. */
  readonly changeCents: number;
  /** True when the category had no expenses in the previous period. */
  readonly isNew: boolean;
}

const UNKNOWN_CATEGORY = { id: 'sem-categoria', name: 'Sem categoria' } as const;

/** One item per day of the period, including days without expenses. */
export function dailyExpenses(
  transactions: readonly Transaction[],
  period: PeriodRange,
): readonly DailyTotal[] {
  const totals = new Map<string, number>();
  for (const tx of transactions) {
    if (tx.type === 'expense') {
      totals.set(tx.date, (totals.get(tx.date) ?? 0) + tx.amountCents);
    }
  }
  return listPeriodDays(period).map((date) => ({ date, totalCents: totals.get(date) ?? 0 }));
}

/** The most expensive transactions of the period, largest first. */
export function largestExpenses(
  transactions: readonly Transaction[],
  period: PeriodRange,
  limit = 5,
): readonly Transaction[] {
  return transactions
    .filter((tx) => tx.type === 'expense' && isDateInPeriod(tx.date, period))
    .sort((a, b) => b.amountCents - a.amountCents || b.date.localeCompare(a.date))
    .slice(0, limit);
}

/** Running total per day. The array index is the day within the period; stops at `until`. */
export function cumulativeExpenses(
  transactions: readonly Transaction[],
  period: PeriodRange,
  until = period.end,
): readonly number[] {
  let total = 0;
  return dailyExpenses(transactions, period)
    .filter((day) => day.date <= until)
    .map((day) => (total += day.totalCents));
}

/**
 * Expenses per category, largest first. `until` is the last elapsed day of the current period:
 * the change ignores later days in both periods, so an unfinished month does not look like savings.
 */
export function expensesByCategory(
  transactions: readonly Transaction[],
  current: PeriodRange,
  previous: PeriodRange,
  categories: ReadonlyMap<string, Category>,
  until = current.end,
): readonly CategoryInsight[] {
  const elapsedDays = listPeriodDays(current).filter((date) => date <= until).length;
  const previousUntil =
    until >= current.end
      ? previous.end
      : (listPeriodDays(previous)[elapsedDays - 1] ?? previous.end);

  const groups = new Map<
    string,
    { label: string; total: number; toDate: number; previousTotal: number; previousToDate: number }
  >();

  for (const tx of transactions) {
    const inCurrent = isDateInPeriod(tx.date, current);
    if (tx.type !== 'expense' || (!inCurrent && !isDateInPeriod(tx.date, previous))) {
      continue;
    }

    const { id, name } = categories.get(tx.categoryId) ?? UNKNOWN_CATEGORY;
    const group = groups.get(id) ?? {
      label: name,
      total: 0,
      toDate: 0,
      previousTotal: 0,
      previousToDate: 0,
    };
    groups.set(id, group);

    if (inCurrent) {
      group.total += tx.amountCents;
      group.toDate += tx.date <= until ? tx.amountCents : 0;
    } else {
      group.previousTotal += tx.amountCents;
      group.previousToDate += tx.date <= previousUntil ? tx.amountCents : 0;
    }
  }

  const periodTotal = [...groups.values()].reduce((sum, group) => sum + group.total, 0);

  return [...groups.entries()]
    .map(([id, group]) => ({
      id,
      label: group.label,
      totalCents: group.total,
      percentage: periodTotal > 0 ? Math.round((group.total / periodTotal) * 1000) / 10 : 0,
      changeCents: group.toDate - group.previousToDate,
      isNew: group.previousTotal === 0,
    }))
    .filter((item) => item.totalCents > 0 || item.changeCents !== 0)
    .sort((a, b) => b.totalCents - a.totalCents || a.label.localeCompare(b.label, 'pt-BR'));
}
