import { getPeriodRange, listPeriodDays } from '../format';
import { Category, Transaction } from '../models';
import { cumulativeExpenses, dailyExpenses, expensesByCategory, largestExpenses } from './insights';

function tx(
  date: string,
  amountCents: number,
  categoryId = 'a',
  type: Transaction['type'] = 'expense',
): Transaction {
  return {
    id: `${date}-${categoryId}-${amountCents}`,
    title: 'x',
    bank: 'C6 Bank',
    type,
    categoryId,
    date,
    amountCents,
  };
}

const CATEGORIES = new Map<string, Category>(
  ['a', 'b', 'c', 'd', 'e', 'f', 'g'].map((id) => [
    id,
    { id, name: id.toUpperCase(), scope: 'transaction', kind: 'expense' },
  ]),
);
const DEC = getPeriodRange('2026-12-21');
const NOV = getPeriodRange('2026-11-21');

describe('insights', () => {
  it('lists days across months, the year change, and February', () => {
    const custom = listPeriodDays(getPeriodRange('2026-12-15', 10));
    expect(custom).toHaveLength(31);
    expect(custom[0]).toBe('2026-12-10');
    expect(custom.at(-1)).toBe('2027-01-09');
    expect(listPeriodDays(getPeriodRange('2026-02-10'))).toHaveLength(28);
    expect(listPeriodDays(getPeriodRange('2028-02-10'))).toHaveLength(29);
  });

  it('accumulates expenses by day and stops at the given date', () => {
    const items = [
      tx('2026-12-02', 100),
      tx('2026-12-04', 50),
      tx('2026-12-04', 900, 'a', 'income'),
    ];
    expect(cumulativeExpenses(items, DEC, '2026-12-05')).toEqual([0, 100, 100, 150, 150]);
    expect(cumulativeExpenses(items, DEC)).toHaveLength(31);
  });

  it('lists the largest expenses of the period only', () => {
    const items = [
      tx('2026-12-01', 10),
      tx('2026-12-02', 900, 'a', 'income'),
      tx('2026-11-30', 800),
      tx('2026-12-03', 30),
      tx('2026-12-04', 20),
    ];
    expect(largestExpenses(items, DEC, 2).map((item) => item.amountCents)).toEqual([30, 20]);
    expect(largestExpenses([], DEC)).toEqual([]);
  });

  it('keeps days without expenses and ignores other periods', () => {
    const days = dailyExpenses([tx('2026-12-31', 70), tx('2026-11-30', 10)], DEC);
    expect(days).toHaveLength(31);
    expect(days.reduce((sum, day) => sum + day.totalCents, 0)).toBe(70);
  });

  it('compares categories up to the same day of the previous period', () => {
    const items = [
      tx('2026-12-05', 300),
      tx('2026-11-05', 200),
      tx('2026-11-28', 500),
      tx('2026-12-06', 100, 'b'),
      tx('2026-11-03', 40, 'c'),
    ];
    const result = expensesByCategory(items, DEC, NOV, CATEGORIES, '2026-12-21');

    expect(result.map((item) => item.id)).toEqual(['a', 'b', 'c']);
    expect(result[0]).toMatchObject({
      totalCents: 300,
      percentage: 75,
      changeCents: 100,
      isNew: false,
    });
    expect(result[1]).toMatchObject({ isNew: true });
    expect(result[2]).toMatchObject({ totalCents: 0, changeCents: -40 });
  });

  it('compares whole periods once the current one is over', () => {
    const items = [tx('2026-11-05', 200), tx('2026-10-31', 500)];
    const [item] = expensesByCategory(items, NOV, getPeriodRange('2026-10-01'), CATEGORIES);
    expect(item.changeCents).toBe(-300);
  });

  it('groups unknown categories and supports empty periods', () => {
    const items = [tx('2026-12-02', 100, 'x'), tx('2026-12-03', 50, 'y')];
    const result = expensesByCategory(items, DEC, NOV, CATEGORIES);
    expect(result).toHaveLength(1);
    expect(result[0]).toMatchObject({ label: 'Sem categoria', totalCents: 150, percentage: 100 });
    expect(expensesByCategory([], DEC, NOV, CATEGORIES)).toEqual([]);
  });
});
