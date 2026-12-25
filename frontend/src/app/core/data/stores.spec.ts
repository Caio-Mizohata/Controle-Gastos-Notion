import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ApplicationRef } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import {
  flushInitialApiRequests, signIn,
  TEST_REFERENCE_DATE,
  TEST_SETTINGS,
} from '../../testing/http-test-helpers';
import { formatCurrency } from '../format';
import { CategoriesStore } from './categories-store';
import { LoansStore } from './loans-store';
import { SettingsStore } from './settings-store';
import { TransactionsStore } from './transactions-store';

function normalizeSpaces(value: string): string {
  return value.replace(/\u00A0/g, ' ');
}

describe('Domain stores (API-backed)', () => {
  let httpMock: HttpTestingController;
  let appRef: ApplicationRef;
  let settingsStore: SettingsStore;
  let categoriesStore: CategoriesStore;
  let transactionsStore: TransactionsStore;
  let loansStore: LoansStore;

  beforeEach(async () => {
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting()],
    });

    httpMock = TestBed.inject(HttpTestingController);
    signIn();
    appRef = TestBed.inject(ApplicationRef);
    settingsStore = TestBed.inject(SettingsStore);
    categoriesStore = TestBed.inject(CategoriesStore);
    transactionsStore = TestBed.inject(TransactionsStore);
    loansStore = TestBed.inject(LoansStore);

    settingsStore.setReferenceDate(TEST_REFERENCE_DATE);
    appRef.tick();
    flushInitialApiRequests(httpMock);
    await appRef.whenStable();
  });

  afterEach(() => {
    httpMock.verify();
  });

  it('derives summary numbers from API responses for balance, 6-month income average, and open loans', () => {
    expect(transactionsStore.currentPeriodBalanceCents()).toBe(345_000);
    expect(normalizeSpaces(formatCurrency(transactionsStore.currentPeriodBalanceCents()))).toBe(
      'R$ 3.450,00',
    );

    expect(transactionsStore.sixMonthAverageIncomeCents()).toBe(566_667);
    expect(normalizeSpaces(formatCurrency(transactionsStore.sixMonthAverageIncomeCents()))).toBe(
      'R$ 5.666,67',
    );

    expect(loansStore.totalOpenCents()).toBe(53_000);
    expect(normalizeSpaces(formatCurrency(loansStore.totalOpenCents()))).toBe('R$ 530,00');

    expect(loansStore.openTotalsByPerson()).toEqual([
      { person: 'Ana', totalCents: 32_000, count: 1 },
      { person: 'Bruno', totalCents: 21_000, count: 1 },
    ]);
  });

  it('persists new transactions via POST /api/transactions and updates balance', async () => {
    const addPromise = transactionsStore.add({
      title: 'Bônus',
      type: 'income',
      categoryId: 'cat-salario',
      bank: 'C6 Bank',
      date: '2026-12-20',
      amountCents: 55_000,
    });

    const req = httpMock.expectOne('/api/transactions');
    expect(req.request.method).toBe('POST');
    req.flush({ ...req.request.body, id: 'tx-created' });

    await addPromise;
    expect(transactionsStore.currentPeriodBalanceCents()).toBe(400_000);
  });

  it('persists preference changes via PUT /api/settings and updates current period', async () => {
    const updatePromise = settingsStore.updatePreferences({
      currency: 'BRL',
      monthStartDay: 15,
    });

    const req = httpMock.expectOne('/api/settings');
    expect(req.request.method).toBe('PUT');
    req.flush({
      ...TEST_SETTINGS,
      preferences: { currency: 'BRL', monthStartDay: 15 },
    });

    await updatePromise;
    expect(settingsStore.currentPeriod().start).toBe('2026-12-15');
    expect(settingsStore.currentPeriod().end).toBe('2027-01-14');
  });

  it('persists new loans via POST /api/loans and dynamically updates person totals', async () => {
    const addPromise = loansStore.add({
      description: 'Almoço dividido',
      person: 'Carla',
      categoryId: 'loan-pessoal',
      paymentMethod: 'pix',
      bank: 'C6 Bank',
      date: '2026-12-20',
      amountCents: 10_000,
      paid: false,
    });

    const req = httpMock.expectOne('/api/loans');
    expect(req.request.method).toBe('POST');
    req.flush({ ...req.request.body, id: 'loan-created' });

    await addPromise;
    expect(loansStore.totalOpenCents()).toBe(63_000);
    expect(loansStore.openTotalsByPerson().map((item) => item.person)).toEqual([
      'Ana',
      'Bruno',
      'Carla',
    ]);
  });

  it('reloads categories when a transaction changes category', async () => {
    const { id, ...input } = transactionsStore.transactions()[0];
    const updating = transactionsStore.update(id, { ...input, categoryId: 'cat-transferencia' });
    const req = httpMock.expectOne(`/api/transactions/${id}`);
    req.flush({ ...req.request.body, id });
    await updating;

    appRef.tick();
    httpMock.expectOne('/api/categories').flush([]);
    await appRef.whenStable();
    expect(categoriesStore.categories()).toEqual([]);
  });

  it('loads categories from API including Transferência', () => {
    expect(categoriesStore.transactionCategories().map((c) => c.name)).toContain('Transferência');
  });
});
