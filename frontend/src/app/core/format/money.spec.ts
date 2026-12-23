import {
  formatCentsAsMaskedInput,
  formatCurrency,
  formatSignedCurrency,
  parseMaskedCurrencyToCents,
} from './money';

function normalizeSpaces(value: string): string {
  return value.replace(/\u00A0/g, ' ');
}

describe('money formatters', () => {
  it('formats integer cents as pt-BR BRL currency', () => {
    expect(normalizeSpaces(formatCurrency(345_000))).toBe('R$ 3.450,00');
    expect(normalizeSpaces(formatCurrency(566_667))).toBe('R$ 5.666,67');
    expect(normalizeSpaces(formatCurrency(53_000))).toBe('R$ 530,00');
    expect(normalizeSpaces(formatCurrency(0))).toBe('R$ 0,00');
  });

  it('formats signed currency according to transaction type', () => {
    expect(normalizeSpaces(formatSignedCurrency(120_000, 'income'))).toBe('+ R$ 1.200,00');
    expect(normalizeSpaces(formatSignedCurrency(62_000, 'expense'))).toBe('- R$ 620,00');
  });

  it('converts between masked input strings and integer cents', () => {
    expect(formatCentsAsMaskedInput(345_000)).toBe('3.450,00');
    expect(parseMaskedCurrencyToCents('R$ 3.450,00')).toBe(345_000);
    expect(parseMaskedCurrencyToCents('1250')).toBe(1_250);
    expect(parseMaskedCurrencyToCents('')).toBe(0);
  });
});
