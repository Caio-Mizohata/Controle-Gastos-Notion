import { registerLocaleData } from '@angular/common';
import { provideHttpClient, withInterceptors } from '@angular/common/http';
import localePt from '@angular/common/locales/pt';
import { ApplicationConfig, LOCALE_ID, provideBrowserGlobalErrorListeners } from '@angular/core';
import { provideRouter, withComponentInputBinding } from '@angular/router';
import { provideHlmSidebarConfig } from '@spartan-ng/helm/sidebar';
import { routes } from './app.routes';
import { apiErrorInterceptor, authInterceptor } from './core/http';

registerLocaleData(localePt);

export const appConfig: ApplicationConfig = {
  providers: [
    provideBrowserGlobalErrorListeners(),
    provideRouter(routes, withComponentInputBinding()),
    provideHttpClient(withInterceptors([apiErrorInterceptor, authInterceptor])),
    provideHlmSidebarConfig({
      sidebarWidth: '240px',
      closeMobileSidebarOnMenuButtonClick: true,
    }),
    { provide: LOCALE_ID, useValue: 'pt-BR' },
  ],
};
