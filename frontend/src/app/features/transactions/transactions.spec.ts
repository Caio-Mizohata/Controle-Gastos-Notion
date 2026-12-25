import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { SettingsStore, TransactionsStore } from '../../core/data';
import { flushInitialApiRequests, signIn, TEST_CATEGORIES, TEST_REFERENCE_DATE } from '../../testing/http-test-helpers';
import { Transactions } from './transactions';

function normalizeSpaces(value: string): string {
  return value.replace(/\u00A0/g, ' ');
}

describe('Transactions page', () => {
  let httpMock: HttpTestingController;

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [Transactions],
      providers: [provideHttpClient(), provideHttpClientTesting()],
    }).compileComponents();

    httpMock = TestBed.inject(HttpTestingController);
    signIn();
    TestBed.inject(SettingsStore).setReferenceDate(TEST_REFERENCE_DATE);
  });

  afterEach(() => {
    httpMock.verify();
  });

  it('renders current period summary cards and table rows from API', async () => {
    const fixture = TestBed.createComponent(Transactions);
    fixture.detectChanges();
    flushInitialApiRequests(httpMock);
    await fixture.whenStable();
    fixture.detectChanges();

    const text = normalizeSpaces((fixture.nativeElement as HTMLElement).textContent ?? '');
    expect(text).toContain('R$ 6.400,00');
    expect(text).toContain('R$ 2.950,00');
    expect(text).not.toContain('Saldo disponível');
    expect(text).toContain('Salário mensal');
    expect(text).toContain('Aluguel e condomínio');
  });

  it('updates table when filtering by search query', async () => {
    const fixture = TestBed.createComponent(Transactions);
    fixture.detectChanges();
    flushInitialApiRequests(httpMock);
    await fixture.whenStable();
    fixture.detectChanges();

    const input = (fixture.nativeElement as HTMLElement).querySelector(
      '#tx-search',
    ) as HTMLInputElement;
    input.value = 'Supermercado';
    input.dispatchEvent(new Event('input'));
    await fixture.whenStable();
    fixture.detectChanges();

    const rows = (fixture.nativeElement as HTMLElement).querySelectorAll('tbody tr');
    expect(rows.length).toBe(1);
    expect(rows[0]?.textContent).toContain('Supermercado do mês');
  });

  it('updates table and balance when a transaction is added and deleted via API', async () => {
    const fixture = TestBed.createComponent(Transactions);
    const store = TestBed.inject(TransactionsStore);
    fixture.detectChanges();
    flushInitialApiRequests(httpMock);
    await fixture.whenStable();
    fixture.detectChanges();

    const addPromise = store.add({
      title: 'Reembolso viagem',
      type: 'income',
      categoryId: 'cat-freelance',
      bank: 'C6 Bank',
      date: '2026-12-21',
      amountCents: 55_000,
    });
    const postReq = httpMock.expectOne('/api/transactions');
    expect(postReq.request.method).toBe('POST');
    postReq.flush({ ...postReq.request.body, id: 'tx-new' });
    const created = await addPromise;

    await fixture.whenStable();
    fixture.detectChanges();

    let text = normalizeSpaces((fixture.nativeElement as HTMLElement).textContent ?? '');
    expect(text).toContain('Reembolso viagem');
    expect(text).toContain('R$ 6.950,00');

    const removePromise = store.remove(created.id);
    const delReq = httpMock.expectOne('/api/transactions/tx-new');
    expect(delReq.request.method).toBe('DELETE');
    delReq.flush(null);
    await removePromise;
    TestBed.tick();
    httpMock.expectOne('/api/categories').flush(TEST_CATEGORIES);

    await fixture.whenStable();
    fixture.detectChanges();

    text = normalizeSpaces((fixture.nativeElement as HTMLElement).textContent ?? '');
    expect(text).not.toContain('Reembolso viagem');
    expect(text).toContain('R$ 6.400,00');
  });

  it('only deletes a transaction after the user confirms', async () => {
    const fixture = TestBed.createComponent(Transactions);
    fixture.detectChanges();
    flushInitialApiRequests(httpMock);
    await fixture.whenStable();
    fixture.detectChanges();

    const dialogButton = (label: string) =>
      Array.from(document.querySelectorAll<HTMLButtonElement>('hlm-dialog-content button')).find(
        (button) => button.textContent?.trim() === label,
      );
    const deleteButton = (fixture.nativeElement as HTMLElement).querySelector<HTMLButtonElement>(
      'button[aria-label="Excluir Supermercado do mês"]',
    )!;

    deleteButton.click();
    await fixture.whenStable();
    httpMock.expectNone('/api/transactions/tx-4');

    dialogButton('Excluir')!.click();
    const delReq = httpMock.expectOne('/api/transactions/tx-4');
    expect(delReq.request.method).toBe('DELETE');
    delReq.flush(null);
    await Promise.resolve();
    await vi.waitFor(() => {
      TestBed.tick();
      httpMock.expectOne('/api/categories').flush(TEST_CATEGORIES);
    });
    await fixture.whenStable();
  });
});
