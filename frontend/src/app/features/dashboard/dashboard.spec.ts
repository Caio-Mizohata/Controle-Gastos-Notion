import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { SettingsStore } from '../../core/data';
import { flushInitialApiRequests, signIn, TEST_REFERENCE_DATE } from '../../testing/http-test-helpers';
import { Dashboard } from './dashboard';

function normalizeSpaces(value: string): string {
  return value.replace(/\u00A0/g, ' ');
}

describe('Dashboard page', () => {
  let httpMock: HttpTestingController;

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [Dashboard],
      providers: [provideRouter([]), provideHttpClient(), provideHttpClientTesting()],
    }).compileComponents();

    httpMock = TestBed.inject(HttpTestingController);
    signIn();
    TestBed.inject(SettingsStore).setReferenceDate(TEST_REFERENCE_DATE);
  });

  afterEach(() => {
    httpMock.verify();
  });

  it('renders summary cards, charts, legend, and recent transactions from API', async () => {
    const fixture = TestBed.createComponent(Dashboard);
    fixture.detectChanges();
    flushInitialApiRequests(httpMock);
    await fixture.whenStable();
    fixture.detectChanges();

    const el = fixture.nativeElement as HTMLElement;
    const text = normalizeSpaces(el.textContent ?? '');

    expect(text).toContain('R$ 6.400,00');
    expect(text).toContain('R$ 2.950,00');
    expect(text).not.toContain('Saldo disponível');
    expect(text).toContain('Receitas × Despesas');
    expect(text).toContain('Despesas por categoria');
    expect(text).toContain('Moradia');
    expect(text).toContain('Últimas movimentações');

    expect(el.querySelector('app-bar-chart svg')).not.toBeNull();
    expect(el.querySelector('app-bar-chart table.sr-only')).not.toBeNull();
    expect(el.querySelector('app-donut-chart svg')).not.toBeNull();
    expect(el.querySelectorAll('app-donut-chart ul li').length).toBeGreaterThan(0);
  });

  it('requests the previous period when the user goes back one month', async () => {
    const fixture = TestBed.createComponent(Dashboard);
    fixture.detectChanges();
    flushInitialApiRequests(httpMock);
    await fixture.whenStable();
    fixture.detectChanges();

    const el = fixture.nativeElement as HTMLElement;
    el.querySelector<HTMLButtonElement>('button[aria-label="Mês anterior"]')!.click();
    fixture.detectChanges();

    const request = httpMock.expectOne((r) => r.url.startsWith('/api/dashboard/summary'));
    expect(request.request.url).toContain('referenceDate=2026-11-01');
    request.flush('erro', { status: 500, statusText: 'Server Error' });
    await fixture.whenStable();
    fixture.detectChanges();

    expect(el.textContent).toContain('Novembro 2026');
    expect(el.textContent).toContain('Não foi possível carregar os dados');
  });

  it('renders the expense charts and follows the displayed period', async () => {
    const fixture = TestBed.createComponent(Dashboard);
    fixture.detectChanges();
    flushInitialApiRequests(httpMock);
    await fixture.whenStable();
    fixture.detectChanges();

    const el = fixture.nativeElement as HTMLElement;
    expect(el.querySelector('app-line-chart svg')).not.toBeNull();
    expect(el.querySelectorAll('app-ranking-chart li')).toHaveLength(2);
    expect(el.querySelectorAll('app-calendar-heatmap button')).toHaveLength(31);
    expect(el.textContent).toMatch(
      /Maiores gastos do mês.*Aluguel e condomínio.*Supermercado do mês/s,
    );

    el.querySelector<HTMLButtonElement>('button[aria-label="Mês anterior"]')!.click();
    fixture.detectChanges();
    flushInitialApiRequests(httpMock);
    await fixture.whenStable();
    fixture.detectChanges();

    expect(el.textContent).toContain('Variação em relação a Outubro 2026.');
    expect(el.querySelector('app-calendar-heatmap')).toBeNull();
    expect(el.textContent).not.toContain('Maiores gastos do mês');
  });

  it('keeps the summary when only the expense charts fail to load', async () => {
    const fixture = TestBed.createComponent(Dashboard);
    fixture.detectChanges();
    httpMock.expectOne('/api/transactions').flush('erro', { status: 500, statusText: 'Error' });
    flushInitialApiRequests(httpMock);
    await fixture.whenStable();
    fixture.detectChanges();

    const el = fixture.nativeElement as HTMLElement;
    expect(el.querySelectorAll('app-load-error')).toHaveLength(1);
    expect(el.querySelector('app-bar-chart svg')).not.toBeNull();
  });

  it('moves through the calendar with the arrow keys', async () => {
    const fixture = TestBed.createComponent(Dashboard);
    fixture.detectChanges();
    flushInitialApiRequests(httpMock);
    await fixture.whenStable();
    fixture.detectChanges();

    const calendar = (fixture.nativeElement as HTMLElement).querySelector('app-calendar-heatmap')!;
    const active = () => calendar.querySelector('button[tabindex="0"]')!;
    expect(active().getAttribute('aria-label')).toContain('05/12/2026');

    active().dispatchEvent(new KeyboardEvent('keydown', { key: 'ArrowDown', bubbles: true }));
    fixture.detectChanges();
    expect(active().getAttribute('aria-label')).toContain('12/12/2026');
  });
});
