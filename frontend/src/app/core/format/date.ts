import { Pipe, PipeTransform } from '@angular/core';

export interface PeriodRange {
  readonly start: string;
  readonly end: string;
  readonly year: number;
  readonly month: number; // 1-12
  readonly label: string;
  readonly shortLabel: string;
}

const MONTH_NAMES = [
  'Janeiro',
  'Fevereiro',
  'Março',
  'Abril',
  'Maio',
  'Junho',
  'Julho',
  'Agosto',
  'Setembro',
  'Outubro',
  'Novembro',
  'Dezembro',
] as const;

const MONTH_SHORT_NAMES = [
  'Jan',
  'Fev',
  'Mar',
  'Abr',
  'Mai',
  'Jun',
  'Jul',
  'Ago',
  'Set',
  'Out',
  'Nov',
  'Dez',
] as const;

function pad2(value: number): string {
  return String(value).padStart(2, '0');
}

export function formatIsoDateParts(year: number, month: number, day: number): string {
  return `${year}-${pad2(month)}-${pad2(day)}`;
}

export function parseIsoDate(isoDate: string): { year: number; month: number; day: number } {
  const match = /^(\d{4})-(\d{2})-(\d{2})$/.exec(isoDate.trim());
  if (!match) {
    throw new Error(`Invalid ISO date: "${isoDate}". Expected YYYY-MM-DD.`);
  }
  return {
    year: Number.parseInt(match[1], 10),
    month: Number.parseInt(match[2], 10),
    day: Number.parseInt(match[3], 10),
  };
}

export function isValidIsoDate(isoDate: string): boolean {
  const match = /^(\d{4})-(\d{2})-(\d{2})$/.exec(isoDate.trim());
  if (!match) {
    return false;
  }
  const year = Number.parseInt(match[1], 10);
  const month = Number.parseInt(match[2], 10);
  const day = Number.parseInt(match[3], 10);
  if (month < 1 || month > 12) {
    return false;
  }
  return day >= 1 && day <= daysInMonth(year, month);
}

export function daysInMonth(year: number, month: number): number {
  return new Date(Date.UTC(year, month, 0)).getUTCDate();
}

export function formatIsoDate(isoDate: string): string {
  if (!isValidIsoDate(isoDate)) {
    return isoDate;
  }
  const { year, month, day } = parseIsoDate(isoDate);
  return `${pad2(day)}/${pad2(month)}/${year}`;
}

function addMonths(year: number, month: number, delta: number): { year: number; month: number } {
  const zeroBased = year * 12 + (month - 1) + delta;
  const nextYear = Math.floor(zeroBased / 12);
  const nextMonth = ((zeroBased % 12) + 12) % 12 + 1;
  return { year: nextYear, month: nextMonth };
}

function buildPeriodForAnchor(year: number, month: number, monthStartDay: number): PeriodRange {
  const clampedStartDay = Math.min(Math.max(Math.trunc(monthStartDay), 1), 28);
  const startDay = Math.min(clampedStartDay, daysInMonth(year, month));
  const start = formatIsoDateParts(year, month, startDay);

  let end: string;
  if (clampedStartDay === 1) {
    end = formatIsoDateParts(year, month, daysInMonth(year, month));
  } else {
    const next = addMonths(year, month, 1);
    const endDay = Math.min(clampedStartDay - 1, daysInMonth(next.year, next.month));
    end = formatIsoDateParts(next.year, next.month, endDay);
  }

  return {
    start,
    end,
    year,
    month,
    label: `${MONTH_NAMES[month - 1]} ${year}`,
    shortLabel: MONTH_SHORT_NAMES[month - 1],
  };
}

/**
 * Computes the active financial period containing `referenceIsoDate` (YYYY-MM-DD),
 * respecting the user's `monthStartDay` preference (1..28).
 */
export function getPeriodRange(referenceIsoDate: string, monthStartDay = 1): PeriodRange {
  const { year, month, day } = parseIsoDate(referenceIsoDate);
  const clampedStartDay = Math.min(Math.max(Math.trunc(monthStartDay), 1), 28);

  if (clampedStartDay === 1 || day >= clampedStartDay) {
    return buildPeriodForAnchor(year, month, clampedStartDay);
  }

  const prev = addMonths(year, month, -1);
  return buildPeriodForAnchor(prev.year, prev.month, clampedStartDay);
}

/**
 * Returns `count` consecutive financial periods ending at the period containing `referenceIsoDate`,
 * ordered chronologically from oldest to newest.
 */
export function getLastNPeriods(
  referenceIsoDate: string,
  count: number,
  monthStartDay = 1,
): PeriodRange[] {
  const current = getPeriodRange(referenceIsoDate, monthStartDay);
  const periods: PeriodRange[] = [];

  for (let offset = -(count - 1); offset <= 0; offset++) {
    const target = addMonths(current.year, current.month, offset);
    periods.push(buildPeriodForAnchor(target.year, target.month, monthStartDay));
  }

  return periods;
}

/** Every day of the period, in order, as YYYY-MM-DD. */
export function listPeriodDays(period: Pick<PeriodRange, 'start' | 'end'>): string[] {
  const { year, month, day } = parseIsoDate(period.start);
  const days: string[] = [];

  for (let offset = 0; ; offset++) {
    const isoDate = new Date(Date.UTC(year, month - 1, day + offset)).toISOString().slice(0, 10);
    if (isoDate > period.end) {
      return days;
    }
    days.push(isoDate);
  }
}

/** 0 is Sunday, 6 is Saturday. */
export function getWeekday(isoDate: string): number {
  const { year, month, day } = parseIsoDate(isoDate);
  return new Date(Date.UTC(year, month - 1, day)).getUTCDay();
}

export function isDateInPeriod(
  isoDate: string,
  period: Pick<PeriodRange, 'start' | 'end'>,
): boolean {
  return isoDate >= period.start && isoDate <= period.end;
}

@Pipe({
  name: 'isoDate',
})
export class IsoDatePipe implements PipeTransform {
  transform(isoDate: string): string {
    return formatIsoDate(isoDate);
  }
}
