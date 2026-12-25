import { HttpTestingController } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { Session } from '../core/auth/session';
import {
  AuthUser,
  Category,
  Loan,
  NotionOutboxSummary,
  Transaction,
  UserSettings,
} from '../core/models';

export const TEST_REFERENCE_DATE = '2026-12-21';

export const TEST_CATEGORIES: Category[] = [
  { id: 'cat-salario', name: 'Salário', scope: 'transaction', kind: 'income' },
  { id: 'cat-freelance', name: 'Freelance', scope: 'transaction', kind: 'income' },
  { id: 'cat-moradia', name: 'Moradia', scope: 'transaction', kind: 'expense' },
  { id: 'cat-alimentacao', name: 'Alimentação', scope: 'transaction', kind: 'expense' },
  { id: 'cat-transferencia', name: 'Transferência', scope: 'transaction', kind: 'both' },
  { id: 'loan-pessoal', name: 'Pessoal', scope: 'loan', kind: 'expense' },
  { id: 'loan-viagem', name: 'Viagem', scope: 'loan', kind: 'expense' },
];

export const TEST_TRANSACTIONS: Transaction[] = [
  {
    id: 'tx-1',
    title: 'Salário mensal',
    type: 'income',
    categoryId: 'cat-salario',
    bank: 'Santander',
    date: '2026-12-05',
    amountCents: 520_000,
  },
  {
    id: 'tx-2',
    title: 'Projeto freelance',
    type: 'income',
    categoryId: 'cat-freelance',
    bank: 'C6 Bank',
    date: '2026-12-14',
    amountCents: 120_000,
  },
  {
    id: 'tx-3',
    title: 'Aluguel e condomínio',
    type: 'expense',
    categoryId: 'cat-moradia',
    bank: 'Santander',
    date: '2026-12-05',
    amountCents: 233_000,
  },
  {
    id: 'tx-4',
    title: 'Supermercado do mês',
    type: 'expense',
    categoryId: 'cat-alimentacao',
    bank: 'C6 Bank',
    date: '2026-12-10',
    amountCents: 62_000,
  },
  {
    id: 'tx-nov',
    title: 'Salário novembro',
    type: 'income',
    categoryId: 'cat-salario',
    bank: 'Santander',
    date: '2026-11-05',
    amountCents: 560_000,
  },
  {
    id: 'tx-oct',
    title: 'Salário outubro',
    type: 'income',
    categoryId: 'cat-salario',
    bank: 'Santander',
    date: '2026-10-05',
    amountCents: 580_000,
  },
  {
    id: 'tx-sep',
    title: 'Salário setembro',
    type: 'income',
    categoryId: 'cat-salario',
    bank: 'Santander',
    date: '2026-09-05',
    amountCents: 560_000,
  },
  {
    id: 'tx-aug',
    title: 'Salário agosto',
    type: 'income',
    categoryId: 'cat-salario',
    bank: 'Santander',
    date: '2026-08-05',
    amountCents: 540_000,
  },
  {
    id: 'tx-jul',
    title: 'Salário julho',
    type: 'income',
    categoryId: 'cat-salario',
    bank: 'Santander',
    date: '2026-07-05',
    amountCents: 520_000,
  },
];

export const TEST_LOANS: Loan[] = [
  {
    id: 'loan-1',
    description: 'Ingressos do show',
    person: 'Ana',
    categoryId: 'loan-pessoal',
    paymentMethod: 'pix',
    bank: 'C6 Bank',
    date: '2026-12-08',
    amountCents: 32_000,
    paid: false,
  },
  {
    id: 'loan-2',
    description: 'Passagem de ônibus',
    person: 'Bruno',
    categoryId: 'loan-viagem',
    paymentMethod: 'pix',
    bank: 'Mercado Pago',
    date: '2026-12-11',
    amountCents: 21_000,
    paid: false,
  },
  {
    id: 'loan-3',
    description: 'Jantar de aniversário',
    person: 'Ana',
    categoryId: 'loan-pessoal',
    paymentMethod: 'debit',
    bank: 'C6 Bank',
    date: '2026-11-20',
    amountCents: 15_000,
    paid: true,
  },
];

export const TEST_SETTINGS: UserSettings = {
  profile: { name: 'Usuário Teste', email: 'usuario@exemplo.com' },
  preferences: { currency: 'BRL', monthStartDay: 1 },
  notion: { connected: false },
};

export const TEST_OUTBOX: NotionOutboxSummary = {
  pending: 0,
  paused: 0,
  failed: 0,
  conflicts: 0,
  items: [],
};

export const TEST_USER: AuthUser = {
  id: 'user-1',
  name: 'Usuário Teste',
  email: 'usuario@exemplo.com',
};

/** Stores only read from the API while someone is signed in. */
export function signIn(user: AuthUser = TEST_USER): void {
  TestBed.inject(Session).start(user);
}

export function flushInitialApiRequests(
  httpMock: HttpTestingController,
  overrides: {
    settings?: UserSettings;
    categories?: Category[];
    transactions?: Transaction[];
    loans?: Loan[];
    outbox?: NotionOutboxSummary;
  } = {},
): void {
  for (const req of httpMock.match('/api/settings')) {
    req.flush(overrides.settings ?? TEST_SETTINGS);
  }
  for (const req of httpMock.match((r) => r.url === '/api/sync/notion/outbox')) {
    req.flush(overrides.outbox ?? TEST_OUTBOX);
  }
  for (const req of httpMock.match('/api/categories')) {
    req.flush(overrides.categories ?? TEST_CATEGORIES);
  }
  for (const req of httpMock.match('/api/transactions')) {
    req.flush(overrides.transactions ?? TEST_TRANSACTIONS);
  }
  for (const req of httpMock.match('/api/loans')) {
    req.flush(overrides.loans ?? TEST_LOANS);
  }
  for (const req of httpMock.match((r) => r.url.startsWith('/api/dashboard/summary'))) {
    req.flush({
      periodLabel: 'Dezembro 2026',
      periodStart: '2026-12-01',
      periodEnd: '2026-12-31',
      balanceCents: 345_000,
      incomeCents: 640_000,
      expenseCents: 295_000,
      sixMonthAverageIncomeCents: 566_667,
      lastSixMonths: [
        { start: '2026-07-01', end: '2026-07-31', label: 'Julho 2026', shortLabel: 'Jul', incomeCents: 520_000, expenseCents: 260_000 },
        { start: '2026-08-01', end: '2026-08-31', label: 'Agosto 2026', shortLabel: 'Ago', incomeCents: 540_000, expenseCents: 285_000 },
        { start: '2026-09-01', end: '2026-09-30', label: 'Setembro 2026', shortLabel: 'Set', incomeCents: 560_000, expenseCents: 275_000 },
        { start: '2026-10-01', end: '2026-10-31', label: 'Outubro 2026', shortLabel: 'Out', incomeCents: 580_000, expenseCents: 310_000 },
        { start: '2026-11-01', end: '2026-11-30', label: 'Novembro 2026', shortLabel: 'Nov', incomeCents: 560_000, expenseCents: 290_000 },
        { start: '2026-12-01', end: '2026-12-31', label: 'Dezembro 2026', shortLabel: 'Dez', incomeCents: 640_000, expenseCents: 295_000 },
      ],
      expensesByCategory: [
        { categoryId: 'cat-moradia', categoryName: 'Moradia', totalCents: 233_000, percentage: 79.0 },
        { categoryId: 'cat-alimentacao', categoryName: 'Alimentação', totalCents: 62_000, percentage: 21.0 },
      ],
      recentTransactions: (overrides.transactions ?? TEST_TRANSACTIONS).slice(0, 4),
    });
  }
}
