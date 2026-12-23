import { formatIsoDate, getLastNPeriods, getPeriodRange, isDateInPeriod, isValidIsoDate } from './date';

describe('date and period utilities', () => {
  it('formats ISO dates as DD/MM/YYYY without timezone shift', () => {
    expect(formatIsoDate('2026-12-01')).toBe('01/12/2026');
    expect(formatIsoDate('2026-02-28')).toBe('28/02/2026');
    expect(isValidIsoDate('2026-02-29')).toBe(false);
    expect(isValidIsoDate('2024-02-29')).toBe(true);
  });

  it('computes calendar month range when monthStartDay is 1', () => {
    const period = getPeriodRange('2026-12-21', 1);
    expect(period.start).toBe('2026-12-01');
    expect(period.end).toBe('2026-12-31');
    expect(period.label).toBe('Dezembro 2026');
  });

  it('computes custom period range when monthStartDay is greater than 1', () => {
    // On or after cutoff day (10): Dec 10 -> Jan 09
    const afterCutoff = getPeriodRange('2026-12-15', 10);
    expect(afterCutoff.start).toBe('2026-12-10');
    expect(afterCutoff.end).toBe('2027-01-09');

    // Before cutoff day (10): Nov 10 -> Dec 09
    const beforeCutoff = getPeriodRange('2026-12-05', 10);
    expect(beforeCutoff.start).toBe('2026-11-10');
    expect(beforeCutoff.end).toBe('2026-12-09');

    // Year boundary going backwards: Jan 05 with cutoff 15 -> Dec 15 -> Jan 14
    const yearBoundary = getPeriodRange('2026-01-05', 15);
    expect(yearBoundary.start).toBe('2025-12-15');
    expect(yearBoundary.end).toBe('2026-01-14');
  });

  it('returns the last N consecutive periods in chronological order', () => {
    const periods = getLastNPeriods('2026-12-21', 6, 1);
    expect(periods).toHaveLength(6);
    expect(periods.map((p) => p.shortLabel)).toEqual(['Jul', 'Ago', 'Set', 'Out', 'Nov', 'Dez']);
    expect(periods[0]?.start).toBe('2026-07-01');
    expect(periods[5]?.end).toBe('2026-12-31');
  });

  it('checks date membership inclusively', () => {
    const range = { start: '2026-11-10', end: '2026-12-09' };
    expect(isDateInPeriod('2026-11-10', range)).toBe(true);
    expect(isDateInPeriod('2026-12-09', range)).toBe(true);
    expect(isDateInPeriod('2026-11-09', range)).toBe(false);
    expect(isDateInPeriod('2026-12-10', range)).toBe(false);
  });
});
