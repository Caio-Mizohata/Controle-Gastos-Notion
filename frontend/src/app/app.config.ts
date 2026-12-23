import { registerLocaleData } from '@angular/common';
import { provideHttpClient, withInterceptors } from '@angular/common/http';
import localePt from '@angular/common/locales/pt';
import { ApplicationConfig, LOCALE_ID, provideBrowserGlobalErrorListeners } from '@angular/core';
import { provideRouter } from '@angular/router';
import { provideHlmSidebarConfig } from '@spartan-ng/helm/sidebar';
import { routes } from './app.routes';
import { apiErrorInterceptor } from './core/http';

registerLocaleData(localePt);

export const appConfig: ApplicationConfig = {
  providers: [
    provideBrowserGlobalErrorListeners(),
    provideRouter(routes),
    provideHttpClient(withInterceptors([apiErrorInterceptor])),
    provideHlmSidebarConfig({
      sidebarWidth: '240px',
      closeMobileSidebarOnMenuButtonClick: true,
    }),
    { provide: LOCALE_ID, useValue: 'pt-BR' },
  ],
};
