import { Pipe, PipeTransform } from '@angular/core';
import { TransactionType } from '../models';

const BRL_FORMATTER = new Intl.NumberFormat('pt-BR', {
  style: 'currency',
  currency: 'BRL',
  minimumFractionDigits: 2,
  maximumFractionDigits: 2,
});

const DECIMAL_FORMATTER = new Intl.NumberFormat('pt-BR', {
  minimumFractionDigits: 2,
  maximumFractionDigits: 2,
});

export function formatCurrency(cents: number): string {
  const safeCents = Number.isFinite(cents) ? Math.round(cents) : 0;
  return BRL_FORMATTER.format(safeCents / 100);
}

export function formatSignedCurrency(cents: number, type: TransactionType): string {
  const abs = Math.abs(Number.isFinite(cents) ? Math.round(cents) : 0);
  const sign = type === 'income' ? '+' : '-';
  return `${sign} ${formatCurrency(abs)}`;
}

export function formatCentsAsMaskedInput(cents: number): string {
  const safeCents = Math.max(0, Number.isFinite(cents) ? Math.round(cents) : 0);
  return DECIMAL_FORMATTER.format(safeCents / 100);
}

/**
 * Parses masked digit-entry currency input (e.g. "R$ 1.234,56" or "123456") into integer cents.
 */
export function parseMaskedCurrencyToCents(raw: string): number {
  const digits = raw.replace(/\D/g, '');
  if (!digits) {
    return 0;
  }
  return Number.parseInt(digits, 10);
}

export function formatSignedCentsAsInput(cents: number): string {
  const safe = Number.isFinite(cents) ? Math.round(cents) : 0;
  const formatted = DECIMAL_FORMATTER.format(Math.abs(safe) / 100);
  return safe < 0 ? `-${formatted}` : formatted;
}

export function parseSignedCurrencyToCents(raw: string): number {
  const trimmed = raw.trim();
  const isNegative = trimmed.startsWith('-');
  const digits = trimmed.replace(/\D/g, '');
  if (!digits) {
    return 0;
  }
  const cents = Number.parseInt(digits, 10);
  return isNegative ? -cents : cents;
}

@Pipe({
  name: 'currencyCents',
})
export class CurrencyCentsPipe implements PipeTransform {
  transform(cents: number): string {
    return formatCurrency(cents);
  }
}
