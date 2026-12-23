import { Bank } from './bank.model';

export type TransactionType = 'income' | 'expense';

export interface Transaction {
  readonly id: string;
  readonly title: string;
  readonly type: TransactionType;
  readonly categoryId: string;
  readonly bank: Bank;
  /** Date formatted as YYYY-MM-DD (timezone-independent). */
  readonly date: string;
  /** Always positive integer in cents; sign is derived from `type`. */
  readonly amountCents: number;
}

export type CreateTransactionInput = Omit<Transaction, 'id'>;
