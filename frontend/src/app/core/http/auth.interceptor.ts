import { HttpErrorResponse, HttpInterceptorFn } from '@angular/common/http';
import { inject } from '@angular/core';
import { Router } from '@angular/router';
import { toast } from '@spartan-ng/brain/sonner';
import { catchError, takeUntil, throwError } from 'rxjs';
import { Session } from '../auth/session';
import { API_BASE_URL } from './api-config';

/**
 * Identifies the client to the API (its CSRF check) and ends the session on a 401.
 * Requests in flight are dropped with the session, so a late answer for one user
 * never reaches the next one.
 */
export const authInterceptor: HttpInterceptorFn = (req, next) => {
  if (!req.url.startsWith(`${inject(API_BASE_URL)}/`)) {
    return next(req);
  }

  const session = inject(Session);
  const router = inject(Router);

  return next(req.clone({ setHeaders: { 'X-CG-Client': 'web' } })).pipe(
    catchError((error: unknown) => {
      // Without a session, a 401 is just a failed login or the initial check.
      if (error instanceof HttpErrorResponse && error.status === 401 && session.authenticated()) {
        const returnUrl = router.url;
        session.end();
        toast.error('Sua sessão expirou. Entre novamente.');
        void router.navigate(['/login'], {
          queryParams: returnUrl === '/' ? {} : { returnUrl },
        });
      }
      return throwError(() => error);
    }),
    takeUntil(session.ended),
  );
};
