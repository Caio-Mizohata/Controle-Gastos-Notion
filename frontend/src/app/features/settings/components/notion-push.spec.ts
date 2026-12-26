import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { SettingsStore } from '../../../core/data';
import { NotionIntegrationStatus } from '../../../core/models';
import {
  flushInitialApiRequests,
  signIn,
  TEST_OUTBOX,
  TEST_SETTINGS,
} from '../../../testing/http-test-helpers';
import { NotionPush } from './notion-push';

const READY: NotionIntegrationStatus = {
  connected: true,
  databaseId: 'db-1',
  columnMapping: {
    descriptionPropertyId: 't',
    datePropertyId: 'd',
    amountPropertyId: 'v',
  },
  pushEnabled: true,
};

describe('NotionPush', () => {
  let httpMock: HttpTestingController;
  let fixture: ComponentFixture<NotionPush>;
  let el: HTMLElement;

  beforeEach(() => {
    TestBed.configureTestingModule({
      imports: [NotionPush],
      providers: [provideHttpClient(), provideHttpClientTesting()],
    });
    httpMock = TestBed.inject(HttpTestingController);
    signIn();
  });

  afterEach(() => httpMock.verify());

  async function settle(outbox = TEST_OUTBOX, notion = READY): Promise<void> {
    // The queue is only requested after the settings arrive.
    for (let i = 0; i < 3; i++) {
      await new Promise((resolve) => setTimeout(resolve, 0));
      fixture.detectChanges();
      flushInitialApiRequests(httpMock, { outbox, settings: { ...TEST_SETTINGS, notion } });
    }
    await fixture.whenStable();
    fixture.detectChanges();
  }

  async function render(outbox = TEST_OUTBOX, notion = READY): Promise<void> {
    fixture = TestBed.createComponent(NotionPush);
    el = fixture.nativeElement as HTMLElement;
    fixture.detectChanges();
    await settle(outbox, notion);
  }

  function button(label: string): HTMLButtonElement {
    return Array.from(el.querySelectorAll('button')).find((b) => b.textContent?.trim() === label)!;
  }

  it('stays unavailable, without reading the queue, until the mapping is saved', async () => {
    await render(TEST_OUTBOX, { connected: true, databaseId: 'db-1' });

    expect(button('Ativar envio').disabled).toBe(true);
    expect(el.textContent).not.toContain('Pendentes');
  });

  it('warns that Notion will be changed and turns sending on', async () => {
    await render(TEST_OUTBOX, { ...READY, pushEnabled: false });
    expect(el.textContent).toContain('também modifica a sua base');

    button('Ativar envio').click();
    const req = httpMock.expectOne('/api/integrations/notion/push');
    expect(req.request.body).toEqual({ enabled: true });
    req.flush({ enabled: true, message: 'Envio ativado.' });
    await settle();

    expect(TestBed.inject(SettingsStore).settings().notion.pushEnabled).toBe(true);
    expect(button('Desativar envio')).toBeTruthy();
  });

  it('switches the loans without touching the transactions', async () => {
    const { databaseId, columnMapping } = READY;
    const notion = { ...READY, loans: { databaseId, columnMapping, pushEnabled: false } };
    await render(TEST_OUTBOX, notion);
    fixture.componentRef.setInput('entity', 'loan');
    fixture.detectChanges();
    expect(el.textContent).not.toContain('Comparar nomes');

    button('Ativar envio').click();
    httpMock
      .expectOne('/api/integrations/notion/push?entity=loan')
      .flush({ enabled: true, message: 'Envio ativado.' });
    await settle(TEST_OUTBOX, notion);

    const saved = TestBed.inject(SettingsStore).settings().notion;
    expect([saved.pushEnabled, saved.loans?.pushEnabled]).toEqual([true, true]);
  });

  it('shows both sides of a conflict and keeps the chosen one', async () => {
    await render({
      ...TEST_OUTBOX,
      conflicts: 1,
      items: [
        { jobId: 7, operation: 'update', status: 'conflict', title: 'Mercado', updatedAt: '2026-12-20' },
      ],
    });

    button('Comparar').click();
    httpMock.expectOne('/api/sync/notion/outbox/7').flush({
      jobId: 7,
      operation: 'update',
      app: { title: 'Mercado', date: '2026-12-15', amountCents: 10_000 },
      notion: { title: 'Mercado', date: '2026-12-15', amountCents: 99_900 },
    });
    await settle();
    expect(el.textContent).toContain('100,00');
    expect(el.textContent).toContain('999,00');

    button('Manter o Notion').click();
    const req = httpMock.expectOne('/api/sync/notion/outbox/7/resolve');
    expect(req.request.body).toEqual({ choice: 'notion_wins' });
    req.flush({ message: 'Atualizado.' });
    await settle();

    expect(el.textContent).not.toContain('Manter o Notion');
  });

  it('retries failures', async () => {
    await render({
      ...TEST_OUTBOX,
      failed: 1,
      items: [
        { jobId: 8, operation: 'create', status: 'failed', title: 'Feira', error: 'Recusado.', updatedAt: '2026-12-20' },
      ],
    });
    expect(el.textContent).toContain('Recusado.');

    button('Tentar novamente').click();
    httpMock.expectOne('/api/sync/notion/outbox/retry').flush({ message: 'De volta à fila.' });
    await settle();

    expect(el.textContent).not.toContain('Recusado.');
  });

  it('queues the icons only while sending is on', async () => {
    await render(TEST_OUTBOX, { ...READY, pushEnabled: false });
    expect(button('Aplicar ícones').disabled).toBe(true);

    TestBed.inject(SettingsStore).setNotionStatus(READY);
    fixture.detectChanges();
    button('Aplicar ícones').click();
    httpMock.expectOne('/api/sync/notion/icons').flush({ message: '3 páginas na fila.' });
    await settle({ ...TEST_OUTBOX, pending: 3 });

    expect(el.querySelector('dl')!.textContent).toContain('3');
  });

  it('applies only the selected names', async () => {
    await render();
    button('Comparar nomes').click();
    const first = { transactionId: 1, date: '2026-12-01', amountCents: 100, appTitle: 'A', notionTitle: 'B' };
    httpMock
      .expectOne('/api/sync/notion/names')
      .flush([first, { ...first, transactionId: 2, appTitle: 'C', notionTitle: 'D' }]);
    await settle();
    expect(button('Usar nomes do app').disabled).toBe(true);

    el.querySelectorAll<HTMLInputElement>('li input[type="checkbox"]')[0].click();
    fixture.detectChanges();
    button('Usar nomes do app').click();
    const req = httpMock.expectOne('/api/sync/notion/names');
    expect(req.request.body).toEqual({
      choice: 'postgres_wins',
      items: [{ transactionId: 1, appTitle: 'A', notionTitle: 'B' }],
    });
    req.flush({ message: '1 nome.' });
    await settle();

    expect(el.querySelectorAll('li').length).toBe(1);
  });
});
