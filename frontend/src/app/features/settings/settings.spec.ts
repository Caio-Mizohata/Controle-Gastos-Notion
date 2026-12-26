import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { Router } from '@angular/router';
import { SettingsStore } from '../../core/data';
import { flushInitialApiRequests, signIn, TEST_USER } from '../../testing/http-test-helpers';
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
    signIn();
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

    await new Promise((resolve) => setTimeout(resolve, 0));
    fixture.detectChanges();
    flushInitialApiRequests(httpMock);
    await fixture.whenStable();
    expect(store.settings().notion.databaseId).toBe('db-123');
    expect(store.settings().notion.columnMapping?.descriptionPropertyId).toBe('c_title');
  });

  it('chooses the loans database, saves its columns and imports it', async () => {
    const fixture = TestBed.createComponent(Settings);
    const store = TestBed.inject(SettingsStore);
    fixture.detectChanges();
    flushInitialApiRequests(httpMock);
    await fixture.whenStable();
    store.setNotionStatus({ connected: true, databaseId: 'db-loan', databaseName: 'Empréstimos' });
    fixture.detectChanges();

    const el = fixture.nativeElement as HTMLElement;
    const click = (label: string) =>
      Array.from(el.querySelectorAll('button'))
        .find((b) => b.textContent?.trim() === label)!
        .click();
    const settle = async () => {
      await new Promise((resolve) => setTimeout(resolve, 0));
      fixture.detectChanges();
    };

    click('Empréstimos');
    await settle();
    click('Carregar bases');
    httpMock.expectOne('/api/integrations/notion/databases').flush({
      ok: true,
      message: '',
      databases: [
        { id: 'db-loan', title: 'Empréstimos' },
        { id: 'db-tx', title: 'Gastos' },
      ],
    });
    await settle();
    const select = el.querySelector<HTMLSelectElement>('#notion-database-select')!;
    expect(select.textContent).toContain('em uso em Movimentações');
    // The base in use by the other side is never the default.
    expect(select.value).toBe('db-tx');

    select.value = 'db-loan';
    select.dispatchEvent(new Event('change'));
    await settle();
    click('Salvar base');
    const saved = httpMock.expectOne('/api/integrations/notion/database?entity=loan');
    expect(saved.request.body.databaseId).toBe('db-loan');
    saved.flush({ databaseId: 'db-loan', mappingCleared: true, otherReleased: true, message: 'Salva.' });
    await settle();
    expect(store.settings().notion.databaseId).toBeUndefined();
    expect(store.settings().notion.loans?.databaseId).toBe('db-loan');

    const suggestedMapping = {
      descriptionPropertyId: 't',
      datePropertyId: 'd',
      amountPropertyId: 'v',
      statusPropertyId: 's',
    };
    httpMock.expectOne('/api/integrations/notion/databases/db-loan/properties?entity=loan').flush({
      ok: true,
      message: '',
      properties: [
        { id: 't', name: 'Item', type: 'title', options: [] },
        { id: 'd', name: 'Data', type: 'date', options: [] },
        { id: 'v', name: 'Valor', type: 'number', options: [] },
        { id: 's', name: 'Pago', type: 'checkbox', options: [] },
      ],
      suggestedMapping,
    });
    await settle();
    expect(el.querySelector('#map-type')).toBeNull();
    click('Salvar mapeamento');
    const mapping = httpMock.expectOne('/api/integrations/notion/mapping?entity=loan');
    expect(mapping.request.body).toMatchObject(suggestedMapping);
    mapping.flush({ mapping: suggestedMapping, message: 'Salvo.' });
    await settle();
    flushInitialApiRequests(httpMock);

    click('Sincronizar agora');
    httpMock.expectOne('/api/sync/notion/pull?entity=loan').flush({ message: '1 novo.' });
    await settle();
    const loans = httpMock.match('/api/loans');
    expect(loans.length).toBe(1);
    loans[0].flush([]);
    flushInitialApiRequests(httpMock);
    await settle();
    flushInitialApiRequests(httpMock);
  });

  it('changes the login e-mail with the current password and updates the signed-in user', async () => {
    const fixture = TestBed.createComponent(Settings);
    fixture.detectChanges();
    flushInitialApiRequests(httpMock);
    await fixture.whenStable();

    const el = fixture.nativeElement as HTMLElement;
    const type = (selector: string, value: string) => {
      const input = el.querySelector<HTMLInputElement>(selector)!;
      input.value = value;
      input.dispatchEvent(new Event('input'));
    };
    type('#sec-email', 'novo@exemplo.com');
    type('#sec-email-password', 'senha atual');
    el.querySelector('#sec-email')!
      .closest('form')!
      .dispatchEvent(new Event('submit', { cancelable: true }));

    const req = httpMock.expectOne('/api/auth/email');
    expect(req.request.body).toEqual({
      currentPassword: 'senha atual',
      newEmail: 'novo@exemplo.com',
    });
    req.flush({ user: { ...TEST_USER, email: 'novo@exemplo.com' } });
    await fixture.whenStable();
    fixture.detectChanges();

    expect(el.textContent).toContain('novo@exemplo.com');
    expect(el.querySelector<HTMLInputElement>('#sec-email-password')!.value).toBe('');
  });

  it('opens the download page instead of downloading when the update is manual', async () => {
    const downloadUpdate = vi.fn().mockResolvedValue({ ok: true });
    vi.stubGlobal('desktop', {
      isElectron: true,
      platform: 'darwin',
      downloadUpdate,
      onUpdateStatus: (callback: (status: object) => void) => {
        callback({ state: 'available', version: '9.9.9', manual: true });
        return () => undefined;
      },
    });

    const fixture = TestBed.createComponent(Settings);
    fixture.detectChanges();
    flushInitialApiRequests(httpMock);
    await fixture.whenStable();
    fixture.detectChanges();

    const el = fixture.nativeElement as HTMLElement;
    Array.from(el.querySelectorAll('button'))
      .find((b) => b.textContent?.trim() === 'Abrir página de download')!
      .click();
    await fixture.whenStable();
    fixture.detectChanges();

    expect(downloadUpdate).toHaveBeenCalled();
    expect(el.textContent).toContain('v9.9.9');
    expect(el.textContent).not.toContain('Baixando atualização');
    vi.unstubAllGlobals();
  });

  it('signs out of every device', async () => {
    const fixture = TestBed.createComponent(Settings);
    const navigate = vi.spyOn(TestBed.inject(Router), 'navigateByUrl').mockResolvedValue(true);
    fixture.detectChanges();
    flushInitialApiRequests(httpMock);
    await fixture.whenStable();

    Array.from((fixture.nativeElement as HTMLElement).querySelectorAll('button'))
      .find((b) => b.textContent?.trim() === 'Sair de todos os dispositivos')!
      .click();
    httpMock.expectOne('/api/auth/logout-all').flush(null);
    await fixture.whenStable();

    expect(TestBed.inject(SettingsStore).settings().profile.name).toBe('');
    expect(navigate).toHaveBeenCalledWith('/login');
  });
});
