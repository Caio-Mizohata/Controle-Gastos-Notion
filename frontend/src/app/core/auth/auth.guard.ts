import { inject } from '@angular/core';
import { CanActivateFn, Router } from '@angular/router';
import { AuthStore } from '../data/auth-store';

/** User experience only: the API is what protects the data. */
export const authGuard: CanActivateFn = async (_route, state) => {
  const auth = inject(AuthStore);
  const router = inject(Router);

  if (!(await auth.bootstrap(state.url))) {
    return false;
  }
  if (auth.authenticated()) {
    return true;
  }
  return router.createUrlTree(['/login'], {
    queryParams: state.url === '/' ? {} : { returnUrl: state.url },
  });
};

export const guestGuard: CanActivateFn = async (_route, state) => {
  const auth = inject(AuthStore);
  const router = inject(Router);

  if (!(await auth.bootstrap(state.url))) {
    return false;
  }
  return auth.authenticated() ? router.createUrlTree(['/']) : true;
};
