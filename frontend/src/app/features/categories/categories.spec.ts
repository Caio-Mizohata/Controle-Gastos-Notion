import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { CategoriesStore, SettingsStore } from '../../core/data';
import { flushInitialApiRequests, signIn, TEST_REFERENCE_DATE } from '../../testing/http-test-helpers';
import { Categories } from './categories';

function normalizeSpaces(value: string): string {
  return value.replace(/\u00A0/g, ' ');
}

describe('Categories page', () => {
  let httpMock: HttpTestingController;

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [Categories],
      providers: [provideHttpClient(), provideHttpClientTesting()],
    }).compileComponents();

    httpMock = TestBed.inject(HttpTestingController);
    signIn();
    TestBed.inject(SettingsStore).setReferenceDate(TEST_REFERENCE_DATE);
  });

  afterEach(() => {
    httpMock.verify();
  });

  it('renders transaction and loan categories with current period totals from API', async () => {
    const fixture = TestBed.createComponent(Categories);
    fixture.detectChanges();
    flushInitialApiRequests(httpMock);
    await fixture.whenStable();
    fixture.detectChanges();

    const text = normalizeSpaces((fixture.nativeElement as HTMLElement).textContent ?? '');
    expect(text).toContain('Moradia');
    expect(text).toContain('R$ 2.330,00');
    expect(text).toContain('Transferência');
    expect(text).toContain('Pessoal');
  });

  it('adds a category via POST /api/categories and renders it immediately', async () => {
    const fixture = TestBed.createComponent(Categories);
    const store = TestBed.inject(CategoriesStore);
    fixture.detectChanges();
    flushInitialApiRequests(httpMock);
    await fixture.whenStable();
    fixture.detectChanges();

    const addPromise = store.add({ name: 'Educação', scope: 'transaction', kind: 'expense' });
    const postReq = httpMock.expectOne('/api/categories');
    expect(postReq.request.method).toBe('POST');
    postReq.flush({ id: 'cat-edu', name: 'Educação', scope: 'transaction', kind: 'expense' });
    await addPromise;

    await fixture.whenStable();
    fixture.detectChanges();

    const text = (fixture.nativeElement as HTMLElement).textContent ?? '';
    expect(text).toContain('Educação');
  });

  it('reloads the transactions after renaming a category, since their category id changes', async () => {
    const fixture = TestBed.createComponent(Categories);
    fixture.detectChanges();
    flushInitialApiRequests(httpMock);
    await fixture.whenStable();

    const payload = { name: 'Casa', scope: 'transaction', kind: 'expense' } as const;
    const saving = fixture.componentInstance['handleSaved']({ id: 'cat-moradia', payload });
    httpMock.expectOne('/api/categories/cat-moradia').flush({ id: 'cat-casa', ...payload });
    await saving;

    TestBed.tick();
    httpMock.expectOne('/api/transactions').flush([]);
    await fixture.whenStable();
  });
});
