import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { LoansStore, SettingsStore } from '../../core/data';
import { flushInitialApiRequests, signIn, TEST_REFERENCE_DATE } from '../../testing/http-test-helpers';
import { Loans } from './loans';

function normalizeSpaces(value: string): string {
  return value.replace(/\u00A0/g, ' ');
}

describe('Loans page', () => {
  let httpMock: HttpTestingController;

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [Loans],
      providers: [provideHttpClient(), provideHttpClientTesting()],
    }).compileComponents();

    httpMock = TestBed.inject(HttpTestingController);
    signIn();
    TestBed.inject(SettingsStore).setReferenceDate(TEST_REFERENCE_DATE);
  });

  afterEach(() => {
    httpMock.verify();
  });

  it('renders total open loans and dynamic per-person cards from API', async () => {
    const fixture = TestBed.createComponent(Loans);
    fixture.detectChanges();
    flushInitialApiRequests(httpMock);
    await fixture.whenStable();
    fixture.detectChanges();

    const text = normalizeSpaces((fixture.nativeElement as HTMLElement).textContent ?? '');
    expect(text).toContain('R$ 530,00');
    expect(text).toContain('Ana');
    expect(text).toContain('R$ 320,00');
    expect(text).toContain('Bruno');
    expect(text).toContain('R$ 210,00');
    expect(text).toContain('Não pago');
    expect(text).toContain('Pago');
  });

  it('updates open total when toggling a loan as paid via PUT /api/loans/:id', async () => {
    const fixture = TestBed.createComponent(Loans);
    const store = TestBed.inject(LoansStore);
    fixture.detectChanges();
    flushInitialApiRequests(httpMock);
    await fixture.whenStable();
    fixture.detectChanges();

    const togglePromise = store.togglePaid('loan-2');
    const putReq = httpMock.expectOne('/api/loans/loan-2');
    expect(putReq.request.method).toBe('PUT');
    putReq.flush({ ...putReq.request.body, id: 'loan-2' });
    await togglePromise;

    await fixture.whenStable();
    fixture.detectChanges();

    const text = normalizeSpaces((fixture.nativeElement as HTMLElement).textContent ?? '');
    expect(text).toContain('R$ 320,00');
    expect(text).not.toContain('R$ 530,00');
  });

  it('populates person and category selects in the new loan dialog', async () => {
    const fixture = TestBed.createComponent(Loans);
    fixture.detectChanges();
    flushInitialApiRequests(httpMock);
    await fixture.whenStable();
    fixture.detectChanges();

    const newBtn = Array.from(
      (fixture.nativeElement as HTMLElement).querySelectorAll('button'),
    ).find((btn) => btn.textContent?.includes('Novo empréstimo'));
    expect(newBtn).toBeTruthy();
    newBtn!.click();
    await fixture.whenStable();
    fixture.detectChanges();

    const personSelect = document.getElementById('loan-person') as HTMLSelectElement | null;
    expect(personSelect).toBeTruthy();
    const personOptions = Array.from(personSelect!.options).map((o) => o.value);
    expect(personOptions).toEqual(['', 'Ana', 'Bruno']);

    const categorySelect = document.getElementById('loan-category') as HTMLSelectElement | null;
    expect(categorySelect).toBeTruthy();
    const categoryNames = Array.from(categorySelect!.options).map((o) => o.textContent?.trim());
    expect(categoryNames).toContain('Pessoal');
    expect(categoryNames).toContain('Viagem');
    expect(categoryNames).toContain('Alimentação');
    expect(categoryNames).toContain('Moradia');
  });
});
