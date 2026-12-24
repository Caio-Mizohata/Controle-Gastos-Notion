import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { Title } from '@angular/platform-browser';
import { provideRouter, Router } from '@angular/router';
import { provideHlmSidebarConfig } from '@spartan-ng/helm/sidebar';
import { App } from './app';
import { routes } from './app.routes';
import { flushInitialApiRequests, signIn } from './testing/http-test-helpers';

function ensureMatchMedia(): void {
  if (typeof window.matchMedia === 'function') {
    return;
  }

  Object.defineProperty(window, 'matchMedia', {
    writable: true,
    value: (query: string) => ({
      matches: false,
      media: query,
      onchange: null,
      addListener: () => undefined,
      removeListener: () => undefined,
      addEventListener: () => undefined,
      removeEventListener: () => undefined,
      dispatchEvent: () => false,
    }),
  });
}

describe('App Shell & Routes', () => {
  let httpMock: HttpTestingController;

  beforeEach(async () => {
    ensureMatchMedia();

    await TestBed.configureTestingModule({
      imports: [App],
      providers: [
        provideRouter(routes),
        provideHttpClient(),
        provideHttpClientTesting(),
        provideHlmSidebarConfig({
          sidebarWidth: '240px',
          closeMobileSidebarOnMenuButtonClick: true,
        }),
      ],
    }).compileComponents();

    httpMock = TestBed.inject(HttpTestingController);
    signIn();
  });

  it('should create the app with sidebar, header, and main region', async () => {
    const fixture = TestBed.createComponent(App);
    const router = TestBed.inject(Router);
    await router.navigateByUrl('/');
    fixture.detectChanges();
    flushInitialApiRequests(httpMock);
    await fixture.whenStable();

    const compiled = fixture.nativeElement as HTMLElement;
    expect(compiled.querySelector('app-sidebar')).not.toBeNull();
    expect(compiled.querySelector('app-header')).not.toBeNull();
    expect(compiled.querySelector('main')).not.toBeNull();
    expect(compiled.textContent).toContain('Controle de Gastos');
    expect(compiled.textContent).toContain('GERENCIAMENTO');
    expect(compiled.textContent).toContain('Minha conta');
  });

  it('should navigate across all 7 routes, update title, and set aria-current', async () => {
    const fixture = TestBed.createComponent(App);
    const router = TestBed.inject(Router);
    const title = TestBed.inject(Title);

    const cases = [
      { path: '/', heading: 'Visão geral', docTitle: 'Visão geral | Controle de Gastos' },
      {
        path: '/movimentacoes',
        heading: 'Movimentações',
        docTitle: 'Movimentações | Controle de Gastos',
      },
      { path: '/receitas', heading: 'Receitas', docTitle: 'Receitas | Controle de Gastos' },
      { path: '/despesas', heading: 'Despesas', docTitle: 'Despesas | Controle de Gastos' },
      {
        path: '/emprestimos',
        heading: 'Empréstimos',
        docTitle: 'Empréstimos | Controle de Gastos',
      },
      { path: '/categorias', heading: 'Categorias', docTitle: 'Categorias | Controle de Gastos' },
      {
        path: '/configuracoes',
        heading: 'Configurações',
        docTitle: 'Configurações | Controle de Gastos',
      },
    ];

    for (const { path, heading, docTitle } of cases) {
      await router.navigateByUrl(path);
      fixture.detectChanges();
      flushInitialApiRequests(httpMock);
      await fixture.whenStable();
      fixture.detectChanges();

      const compiled = fixture.nativeElement as HTMLElement;
      expect(compiled.querySelector('h1')?.textContent?.trim()).toBe(heading);
      expect(title.getTitle()).toBe(docTitle);

      const activeLinks = compiled.querySelectorAll('nav a[aria-current="page"]');
      expect(activeLinks.length).toBe(1);
      expect(activeLinks[0]?.textContent?.trim()).toBe(heading);
    }
  });

  it('should redirect unknown paths to the dashboard', async () => {
    const fixture = TestBed.createComponent(App);
    const router = TestBed.inject(Router);

    await router.navigateByUrl('/rota-inexistente');
    fixture.detectChanges();
    flushInitialApiRequests(httpMock);
    await fixture.whenStable();

    expect(router.url).toBe('/');
    const compiled = fixture.nativeElement as HTMLElement;
    expect(compiled.querySelector('h1')?.textContent?.trim()).toBe('Visão geral');
  });
});
