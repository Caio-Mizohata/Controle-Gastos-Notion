import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { SettingsStore } from '../../core/data';
import { flushInitialApiRequests, signIn, TEST_REFERENCE_DATE } from '../../testing/http-test-helpers';
import { Expenses } from './expenses';

function normalizeSpaces(value: string): string {
  return value.replace(/\u00A0/g, ' ');
}

describe('Expenses page', () => {
  let httpMock: HttpTestingController;

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [Expenses],
      providers: [provideHttpClient(), provideHttpClientTesting()],
    }).compileComponents();

    httpMock = TestBed.inject(HttpTestingController);
    signIn();
    TestBed.inject(SettingsStore).setReferenceDate(TEST_REFERENCE_DATE);
  });

  afterEach(() => {
    httpMock.verify();
  });

  it('renders monthly expense total, top category, and only expense rows from API', async () => {
    const fixture = TestBed.createComponent(Expenses);
    fixture.detectChanges();
    flushInitialApiRequests(httpMock);
    await fixture.whenStable();
    fixture.detectChanges();

    const text = normalizeSpaces((fixture.nativeElement as HTMLElement).textContent ?? '');

    expect(text).toContain('R$ 2.950,00');
    expect(text).toContain('Moradia');
    expect(text).toContain('Aluguel e condomínio');
    expect(text).not.toContain('Salário mensal');
  });
});
