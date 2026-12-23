import { HttpClient, HttpErrorResponse, provideHttpClient, withInterceptors } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { firstValueFrom } from 'rxjs';
import { apiErrorInterceptor, resolveHttpErrorMessage } from './api-error.interceptor';

describe('apiErrorInterceptor', () => {
  let http: HttpClient;
  let httpMock: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [
        provideHttpClient(withInterceptors([apiErrorInterceptor])),
        provideHttpClientTesting(),
      ],
    });
    http = TestBed.inject(HttpClient);
    httpMock = TestBed.inject(HttpTestingController);
  });

  afterEach(() => {
    httpMock.verify();
  });

  it('prefers server message when provided', () => {
    const err = new HttpErrorResponse({
      status: 400,
      error: { message: 'Token do Notion expirado.' },
    });
    expect(resolveHttpErrorMessage(err)).toBe('Token do Notion expirado.');
  });

  it('maps status 0 and 500 to user-friendly Portuguese messages', () => {
    expect(resolveHttpErrorMessage(new HttpErrorResponse({ status: 0 }))).toContain(
      'conectar ao servidor',
    );
    expect(resolveHttpErrorMessage(new HttpErrorResponse({ status: 500 }))).toContain(
      'Erro interno no servidor',
    );
  });

  it('rethrows HttpErrorResponse through the interceptor', async () => {
    const promise = firstValueFrom(http.get('/api/transactions'));
    const req = httpMock.expectOne('/api/transactions');
    req.flush({ message: 'Falha simulada' }, { status: 500, statusText: 'Server Error' });

    await expect(promise).rejects.toBeInstanceOf(HttpErrorResponse);
  });
});
