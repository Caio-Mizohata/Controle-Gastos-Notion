export const BANKS = [
  'C6 Bank',
  'Santander',
  'Cédula',
  'Mercado Pago',
  'Não informado',
] as const;

export type Bank = (typeof BANKS)[number];
