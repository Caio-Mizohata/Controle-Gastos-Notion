import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { SettingsStore } from '../../core/data';
import { flushInitialApiRequests } from '../../testing/http-test-helpers';
import { Settings } from './settings';

describe('Settings page', () => {
  let httpMock: HttpTestingController;

  beforeEach(async () => {
    localStorage.clear();
    await TestBed.configureTestingModule({
      imports: [Settings],
      providers: [provideHttpClient(), provideHttpClientTesting()],
    }).compileComponents();

    httpMock = TestBed.inject(HttpTestingController);
  });

  afterEach(() => {
    httpMock.verify();
  });

  it('renders the 3 settings sections and the Notion card in disconnected state from API', async () => {
    const fixture = TestBed.createComponent(Settings);
    fixture.detectChanges();
    flushInitialApiRequests(httpMock);
    await fixture.whenStable();
    fixture.detectChanges();

    const text = (fixture.nativeElement as HTMLElement).textContent ?? '';
    expect(text).toContain('Perfil');
    expect(text).toContain('Preferências');
    expect(text).toContain('Segurança');
    expect(text).not.toContain('Notificações');
    expect(text).toContain('Integração com o Notion');
    expect(text).toContain('Não conectado');
  });

  it('navigates between Perfil, Preferências and Segurança cards in the carousel', async () => {
    const fixture = TestBed.createComponent(Settings);
    fixture.detectChanges();
    flushInitialApiRequests(httpMock);
    await fixture.whenStable();
    fixture.detectChanges();

    const el = fixture.nativeElement as HTMLElement;
    const nextBtn = el.querySelector<HTMLButtonElement>('button[aria-label="Próximo card"]');
    expect(el.textContent).toContain('1 / 3');

    nextBtn?.click();
    fixture.detectChanges();
    expect(el.textContent).toContain('2 / 3');

    const secBtn = Array.from(el.querySelectorAll('button')).find(
      (b) => b.textContent?.trim() === 'Segurança',
    );
    secBtn?.click();
    fixture.detectChanges();
    expect(el.textContent).toContain('3 / 3');

    nextBtn?.click();
    fixture.detectChanges();
    expect(el.textContent).toContain('1 / 3');
  });

  it('connects to Notion via POST /api/integrations/notion/connect, updates status, and never writes token to localStorage', async () => {
    const fixture = TestBed.createComponent(Settings);
    const store = TestBed.inject(SettingsStore);
    fixture.detectChanges();
    flushInitialApiRequests(httpMock);
    await fixture.whenStable();
    fixture.detectChanges();

    const tokenInput = (fixture.nativeElement as HTMLElement).querySelector(
      '#notion-token',
    ) as HTMLInputElement;
    tokenInput.value = 'ntn_test_token_123456';
    tokenInput.dispatchEvent(new Event('input'));

    const connectBtn = Array.from(
      (fixture.nativeElement as HTMLElement).querySelectorAll('button'),
    ).find((b) => b.textContent?.trim() === 'Conectar');
    connectBtn?.click();

    const req = httpMock.expectOne('/api/integrations/notion/connect');
    expect(req.request.method).toBe('POST');
    expect(req.request.body).toEqual({ token: 'ntn_test_token_123456' });
    req.flush({
      ok: true,
      message: 'Notion conectado com sucesso.',
      workspaceName: 'Finanças Pessoais',
      databaseName: 'Controle de Gastos',
    });

    await fixture.whenStable();
    fixture.detectChanges();

    expect(store.settings().notion.connected).toBe(true);
    expect(localStorage.length).toBe(0);
    expect((fixture.nativeElement as HTMLElement).textContent).toContain('Conectado');
    expect((fixture.nativeElement as HTMLElement).textContent).toContain('Sincronizar agora');
  });

  it('loads Notion databases, saves selected database, loads columns and saves column mapping', async () => {
    const fixture = TestBed.createComponent(Settings);
    const store = TestBed.inject(SettingsStore);
    fixture.detectChanges();
    flushInitialApiRequests(httpMock);
    await fixture.whenStable();

    store.setNotionStatus({ connected: true, workspaceName: 'Finanças' });
    fixture.detectChanges();

    const el = fixture.nativeElement as HTMLElement;
    const loadDbsBtn = Array.from(el.querySelectorAll('button')).find(
      (b) => b.textContent?.trim() === 'Carregar bases',
    );
    loadDbsBtn?.click();

    const dbsReq = httpMock.expectOne('/api/integrations/notion/databases');
    expect(dbsReq.request.method).toBe('POST');
    dbsReq.flush({
      ok: true,
      message: '1 base encontrada.',
      databases: [{ id: 'db-123', title: 'Finanças 2026' }],
    });

    await fixture.whenStable();
    fixture.detectChanges();

    const saveDbBtn = Array.from(el.querySelectorAll('button')).find(
      (b) => b.textContent?.trim() === 'Salvar base',
    );
    saveDbBtn?.click();

    const selectReq = httpMock.expectOne('/api/integrations/notion/database');
    expect(selectReq.request.method).toBe('PUT');
    expect(selectReq.request.body).toEqual({ databaseId: 'db-123', databaseName: 'Finanças 2026' });
    selectReq.flush({
      databaseId: 'db-123',
      databaseName: 'Finanças 2026',
      mappingCleared: true,
      message: 'Base atualizada.',
    });

    await new Promise((resolve) => setTimeout(resolve, 0));
    const propsReq = httpMock.expectOne('/api/integrations/notion/databases/db-123/properties');
    expect(propsReq.request.method).toBe('GET');
    propsReq.flush({
      ok: true,
      message: '3 colunas.',
      properties: [
        { id: 'c_title', name: 'Item', type: 'title', options: [] },
        { id: 'c_date', name: 'Quando', type: 'date', options: [] },
        { id: 'c_val', name: 'Total', type: 'number', options: [] },
      ],
      suggestedMapping: {
        descriptionPropertyId: 'c_title',
        datePropertyId: 'c_date',
        amountPropertyId: 'c_val',
        incomeTypeValues: ['Receita'],
      },
    });

    await new Promise((resolve) => setTimeout(resolve, 0));
    await fixture.whenStable();
    fixture.detectChanges();

    const saveMapBtn = Array.from(el.querySelectorAll('button')).find(
      (b) => b.textContent?.trim() === 'Salvar mapeamento',
    );
    expect(saveMapBtn).toBeTruthy();
    saveMapBtn?.click();

    const mapReq = httpMock.expectOne('/api/integrations/notion/mapping');
    expect(mapReq.request.method).toBe('PUT');
    expect(mapReq.request.body).toMatchObject({
      descriptionPropertyId: 'c_title',
      datePropertyId: 'c_date',
      amountPropertyId: 'c_val',
    });
    mapReq.flush({
      mapping: mapReq.request.body,
      message: 'Mapeamento salvo.',
    });

    await fixture.whenStable();
    expect(store.settings().notion.databaseId).toBe('db-123');
    expect(store.settings().notion.columnMapping?.descriptionPropertyId).toBe('c_title');
  });
});
