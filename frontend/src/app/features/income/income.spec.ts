import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { SettingsStore } from '../../core/data';
import { flushInitialApiRequests, signIn, TEST_REFERENCE_DATE } from '../../testing/http-test-helpers';
import { Income } from './income';

function normalizeSpaces(value: string): string {
  return value.replace(/\u00A0/g, ' ');
}

describe('Income page', () => {
  let httpMock: HttpTestingController;

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [Income],
      providers: [provideHttpClient(), provideHttpClientTesting()],
    }).compileComponents();

    httpMock = TestBed.inject(HttpTestingController);
    signIn();
    TestBed.inject(SettingsStore).setReferenceDate(TEST_REFERENCE_DATE);
  });

  afterEach(() => {
    httpMock.verify();
  });

  it('renders monthly income total, 6-month average, bar chart with sr-only table, and income rows from API', async () => {
    const fixture = TestBed.createComponent(Income);
    fixture.detectChanges();
    flushInitialApiRequests(httpMock);
    await fixture.whenStable();
    fixture.detectChanges();

    const el = fixture.nativeElement as HTMLElement;
    const text = normalizeSpaces(el.textContent ?? '');

    expect(text).toContain('R$ 6.400,00');
    expect(text).toContain('R$ 5.666,67');
    expect(text).toContain('Salário mensal');
    expect(text).not.toContain('Aluguel e condomínio');

    expect(el.querySelector('app-bar-chart svg')).not.toBeNull();
    expect(el.querySelector('app-bar-chart table.sr-only')).not.toBeNull();
  });
});
