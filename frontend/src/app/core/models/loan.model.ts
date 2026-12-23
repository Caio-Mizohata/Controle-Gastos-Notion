import { Bank } from './bank.model';

export const PAYMENT_METHODS = ['pix', 'debit', 'credit', 'boleto'] as const;

export type PaymentMethod = (typeof PAYMENT_METHODS)[number];

export const PAYMENT_METHOD_LABELS: Record<PaymentMethod, string> = {
  pix: 'Pix',
  debit: 'Débito',
  credit: 'Crédito',
  boleto: 'Boleto',
};

export interface Loan {
  readonly id: string;
  readonly description: string;
  readonly person: string;
  readonly categoryId: string;
  readonly paymentMethod: PaymentMethod;
  readonly bank: Bank;
  /** Date formatted as YYYY-MM-DD (mapped to "Mês" in Notion). */
  readonly date: string;
  /** Always positive integer in cents (mapped to "Saídas" in Notion). */
  readonly amountCents: number;
  readonly paid: boolean;
}

export type CreateLoanInput = Omit<Loan, 'id'>;
