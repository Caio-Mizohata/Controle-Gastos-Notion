import { provideHttpClient, withInterceptors } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ApplicationRef, Component } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { provideRouter, Router, withComponentInputBinding } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { toast } from '@spartan-ng/brain/sonner';
import { App } from '../../app';
import { Login } from '../../features/auth/login';
import { Register } from '../../features/auth/register';
import { flushInitialApiRequests, TEST_LOANS, TEST_USER } from '../../testing/http-test-helpers';
import { AuthStore, DashboardStore, LoansStore, SettingsStore, TransactionsStore } from '../data';
import { apiErrorInterceptor, authInterceptor } from '../http';
import { authGuard, guestGuard } from './auth.guard';
import { Session } from './session';

@Component({ template: 'área protegida' })
class Protected {}

const OTHER_USER = { id: 'user-2', name: 'Bia', email: 'bia@exemplo.com' };
const UNAUTHORIZED = { status: 401, statusText: 'Unauthorized' };

describe('Authentication', () => {
  let httpMock: HttpTestingController;
  let auth: AuthStore;
  let session: Session;
  let router: Router;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [
        provideRouter(
          [
            { path: 'login', canActivate: [guestGuard], component: Login },
            { path: 'registro', canActivate: [guestGuard], component: Register },
            { path: '', canActivate: [authGuard], component: Protected },
            { path: 'despesas', canActivate: [authGuard], component: Protected },
            { path: '**', redirectTo: '' },
          ],
          withComponentInputBinding(),
        ),
        provideHttpClient(withInterceptors([apiErrorInterceptor, authInterceptor])),
        provideHttpClientTesting(),
      ],
    });
    httpMock = TestBed.inject(HttpTestingController);
    auth = TestBed.inject(AuthStore);
    session = TestBed.inject(Session);
    router = TestBed.inject(Router);
  });

  afterEach(() => vi.restoreAllMocks());

  const settle = () => new Promise((resolve) => setTimeout(resolve));
  const type = (root: HTMLElement, selector: string, value: string) => {
    const input = root.querySelector<HTMLInputElement>(selector)!;
    input.value = value;
    input.dispatchEvent(new Event('input'));
  };
  const submitForm = (root: HTMLElement) =>
    root.querySelector('form')!.dispatchEvent(new Event('submit', { cancelable: true }));

  /** Opens a page as a visitor and answers the initial requests. */
  async function openAsVisitor(url: string, registrationOpen = false) {
    const harness = await RouterTestingHarness.create();
    const navigation = harness.navigateByUrl(url);
    await settle();
    httpMock.expectOne('/api/auth/me').flush(null, UNAUTHORIZED);
    await navigation;
    httpMock.match('/api/health').forEach((req) => req.flush({ registrationOpen }));
    await settle();
    harness.detectChanges();
    return { harness, root: harness.fixture.nativeElement as HTMLElement };
  }

  it('sends visitors to the login page, once and without an error toast', async () => {
    const error = vi.spyOn(toast, 'error');
    await openAsVisitor('/despesas');

    expect(router.url).toBe('/login?returnUrl=%2Fdespesas');
    expect(error).not.toHaveBeenCalled();
  });

  it('logs in, opens the requested page and keeps nothing in browser storage', async () => {
    const { harness, root } = await openAsVisitor('/despesas');
    type(root, '#login-email', ' usuario@exemplo.com ');
    type(root, '#login-password', ' senha com espaços ');
    submitForm(root);

    const req = httpMock.expectOne('/api/auth/login');
    expect(req.request.headers.get('X-CG-Client')).toBe('web');
    expect(req.request.body).toEqual({
      email: 'usuario@exemplo.com',
      password: ' senha com espaços ',
    });
    req.flush({ user: TEST_USER });
    await settle();
    harness.detectChanges();

    expect(router.url).toBe('/despesas');
    expect(auth.user()).toEqual(TEST_USER);
    expect(localStorage.length + sessionStorage.length).toBe(0);
  });

  it('shows a wrong password in the form, not as an expired session', async () => {
    const error = vi.spyOn(toast, 'error');
    const { harness, root } = await openAsVisitor('/login');
    type(root, '#login-email', 'usuario@exemplo.com');
    type(root, '#login-password', 'errada');
    submitForm(root);
    httpMock
      .expectOne('/api/auth/login')
      .flush({ message: 'E-mail ou senha incorretos.' }, UNAUTHORIZED);
    await settle();
    harness.detectChanges();

    expect(root.querySelector('[role=alert]')?.textContent).toContain('E-mail ou senha incorretos.');
    expect(error).not.toHaveBeenCalled();
    expect(router.url).toBe('/login');
  });

  it('never leaves the app through returnUrl', async () => {
    const { root } = await openAsVisitor('/login?returnUrl=https:%2F%2Fexemplo.com');
    type(root, '#login-email', 'usuario@exemplo.com');
    type(root, '#login-password', 'senha');
    submitForm(root);
    httpMock.expectOne('/api/auth/login').flush({ user: TEST_USER });
    await settle();

    expect(router.url).toBe('/');
  });

  it('offers registration only when it is open', async () => {
    const { root } = await openAsVisitor('/login', false);
    expect(root.querySelector('a[href="/registro"]')).toBeNull();
  });

  it('registers only with matching passwords', async () => {
    const { harness, root } = await openAsVisitor('/registro');
    type(root, '#register-name', 'Bia');
    type(root, '#register-email', 'bia@exemplo.com');
    type(root, '#register-password', 'uma frase bem longa');
    type(root, '#register-confirm', 'outra');
    submitForm(root);
    harness.detectChanges();
    httpMock.expectNone('/api/auth/register');
    expect(root.textContent).toContain('As senhas não coincidem.');

    type(root, '#register-confirm', 'uma frase bem longa');
    submitForm(root);
    const req = httpMock.expectOne('/api/auth/register');
    expect(req.request.body).toEqual({
      name: 'Bia',
      email: 'bia@exemplo.com',
      password: 'uma frase bem longa',
    });
    req.flush({ user: OTHER_USER });
    await settle();
    expect(router.url).toBe('/');
  });

  it('keeps signed-in users away from the login page', async () => {
    session.start(TEST_USER);
    await router.navigateByUrl('/login');
    expect(router.url).toBe('/');
  });

  it('offers to try again, without going to login, when the API is offline', async () => {
    const fixture = TestBed.createComponent(App);
    const navigation = router.navigateByUrl('/despesas');
    await settle();
    httpMock.expectOne('/api/auth/me').error(new ProgressEvent('error'));
    await navigation;
    fixture.detectChanges();

    const root = fixture.nativeElement as HTMLElement;
    expect(root.textContent).toContain('Não foi possível conectar ao servidor');
    expect(router.url).not.toContain('login');

    root.querySelector('button')!.click();
    await settle();
    httpMock.expectOne('/api/auth/me').flush(TEST_USER);
    await settle();
    fixture.detectChanges();
    expect(router.url).toBe('/despesas');
    expect(root.textContent).toContain('área protegida');
    expect(root.textContent).not.toContain('Não foi possível conectar');
  });

  it('requests no data without a session', () => {
    TestBed.inject(TransactionsStore);
    TestBed.inject(LoansStore);
    TestBed.inject(DashboardStore);
    TestBed.tick();
    httpMock.expectNone(() => true);
  });

  it('clears every store on logout and drops late answers for the previous user', async () => {
    session.start(TEST_USER);
    const loans = TestBed.inject(LoansStore);
    const settings = TestBed.inject(SettingsStore);
    const dashboard = TestBed.inject(DashboardStore);
    const transactions = TestBed.inject(TransactionsStore);
    TestBed.tick();
    flushInitialApiRequests(httpMock);
    await TestBed.inject(ApplicationRef).whenStable();
    expect(loans.loans().length).toBe(3);
    expect(transactions.transactions().length).toBeGreaterThan(0);

    dashboard.showPreviousPeriod();
    const lateWrite = loans.remove('loan-1').catch(() => 'cancelada');
    const writeReq = httpMock.expectOne('/api/loans/loan-1');
    loans.reload();
    TestBed.tick();
    const lateRead = httpMock.expectOne('/api/loans');

    const logout = auth.logout();
    httpMock.expectOne('/api/auth/logout').flush(null, { status: 204, statusText: 'No Content' });
    await logout;
    TestBed.tick();

    expect(writeReq.cancelled).toBe(true);
    expect(lateRead.cancelled).toBe(true);
    expect(httpMock.match(() => true).every((req) => req.cancelled)).toBe(true);
    expect(await lateWrite).toBe('cancelada');
    expect(loans.loans()).toEqual([]);
    expect(transactions.transactions()).toEqual([]);
    expect(settings.settings().profile.name).toBe('');
    expect(dashboard.summary().recentTransactions).toEqual([]);

    session.start(OTHER_USER);
    TestBed.tick();
    expect(loans.loans()).toEqual([]);
    expect(dashboard.isCurrentPeriod()).toBe(true);
    flushInitialApiRequests(httpMock, { loans: [TEST_LOANS[1]], transactions: [] });
    await TestBed.inject(ApplicationRef).whenStable();
    expect(loans.loans().map((loan) => loan.id)).toEqual(['loan-2']);
  });

  it('stays signed in when the logout request fails', async () => {
    session.start(TEST_USER);
    const logout = auth.logout();
    httpMock.expectOne('/api/auth/logout').error(new ProgressEvent('error'));
    await expect(logout).rejects.toBeDefined();
    expect(auth.authenticated()).toBe(true);
  });

  it('redirects once, with one message, when the session expires', async () => {
    const error = vi.spyOn(toast, 'error');
    session.start(TEST_USER);
    await router.navigateByUrl('/despesas');
    const navigate = vi.spyOn(router, 'navigate');
    TestBed.inject(LoansStore);
    TestBed.inject(TransactionsStore);
    TestBed.tick();

    httpMock.expectOne('/api/loans').flush(null, UNAUTHORIZED);
    await vi.waitFor(() => expect(router.url).toBe('/login?returnUrl=%2Fdespesas'));

    expect(httpMock.expectOne('/api/transactions').cancelled).toBe(true);
    expect(navigate).toHaveBeenCalledTimes(1);
    expect(error).toHaveBeenCalledTimes(1);
    expect(auth.authenticated()).toBe(false);
  });
});
