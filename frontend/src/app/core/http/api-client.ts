import { HttpClient, HttpContext } from '@angular/common/http';
import { inject, Service } from '@angular/core';
import { Observable } from 'rxjs';
import {
  AuthUser,
  Category,
  CreateCategoryInput,
  CreateLoanInput,
  CreateTransactionInput,
  Loan,
  LoginInput,
  NotionChoice,
  NotionColumnMapping,
  NotionDatabaseSummary,
  NotionEntity,
  NotionNameDifference,
  NotionOutboxComparison,
  NotionPropertyInfo,
  RegisterInput,
  Transaction,
  UserSettings,
} from '../models';
import { API_BASE_URL } from './api-config';
import { SKIP_ERROR_TOAST } from './api-error.interceptor';

/** The API assumes transactions when the entity is omitted. */
function entityOptions(entity: NotionEntity): { params?: { entity: NotionEntity } } {
  return entity === 'transaction' ? {} : { params: { entity } };
}

export interface NotionConnectionResponse {
  readonly ok: boolean;
  readonly message: string;
  readonly workspaceName?: string;
  readonly databaseName?: string;
}

export interface NotionDatabasesResponse {
  readonly ok: boolean;
  readonly message: string;
  readonly databases: readonly NotionDatabaseSummary[];
}

export interface NotionDatabasePropertiesResponse {
  readonly ok: boolean;
  readonly message: string;
  readonly properties: readonly NotionPropertyInfo[];
  readonly suggestedMapping?: NotionColumnMapping | null;
}

export interface AuthResponse {
  readonly user: AuthUser;
}

export interface EmailChangePayload {
  readonly currentPassword: string;
  readonly newEmail: string;
}

export interface HealthResponse {
  readonly registrationOpen: boolean;
}

export interface PasswordChangePayload {
  readonly currentPassword: string;
  readonly newPassword: string;
}

function withoutErrorToast(): { context: HttpContext } {
  return { context: new HttpContext().set(SKIP_ERROR_TOAST, true) };
}

@Service()
export class ApiClient {
  private readonly _http = inject(HttpClient);
  private readonly _baseUrl = inject(API_BASE_URL);

  getHealth(): Observable<HealthResponse> {
    return this._http.get<HealthResponse>(`${this._baseUrl}/health`, withoutErrorToast());
  }

  getCurrentUser(): Observable<AuthUser> {
    return this._http.get<AuthUser>(`${this._baseUrl}/auth/me`, withoutErrorToast());
  }

  login(payload: LoginInput): Observable<AuthResponse> {
    return this._http.post<AuthResponse>(
      `${this._baseUrl}/auth/login`,
      payload,
      withoutErrorToast(),
    );
  }

  register(payload: RegisterInput): Observable<AuthResponse> {
    return this._http.post<AuthResponse>(
      `${this._baseUrl}/auth/register`,
      payload,
      withoutErrorToast(),
    );
  }

  logout(): Observable<void> {
    return this._http.post<void>(`${this._baseUrl}/auth/logout`, null);
  }

  logoutAll(): Observable<void> {
    return this._http.post<void>(`${this._baseUrl}/auth/logout-all`, null);
  }

  changeEmail(payload: EmailChangePayload): Observable<AuthResponse> {
    return this._http.put<AuthResponse>(`${this._baseUrl}/auth/email`, payload);
  }

  getTransactions(): Observable<Transaction[]> {
    return this._http.get<Transaction[]>(`${this._baseUrl}/transactions`);
  }

  createTransaction(payload: CreateTransactionInput): Observable<Transaction> {
    return this._http.post<Transaction>(`${this._baseUrl}/transactions`, payload);
  }

  updateTransaction(id: string, payload: CreateTransactionInput): Observable<Transaction> {
    return this._http.put<Transaction>(`${this._baseUrl}/transactions/${id}`, payload);
  }

  deleteTransaction(id: string): Observable<void> {
    return this._http.delete<void>(`${this._baseUrl}/transactions/${id}`);
  }

  getLoans(): Observable<Loan[]> {
    return this._http.get<Loan[]>(`${this._baseUrl}/loans`);
  }

  createLoan(payload: CreateLoanInput): Observable<Loan> {
    return this._http.post<Loan>(`${this._baseUrl}/loans`, payload);
  }

  updateLoan(id: string, payload: CreateLoanInput): Observable<Loan> {
    return this._http.put<Loan>(`${this._baseUrl}/loans/${id}`, payload);
  }

  deleteLoan(id: string): Observable<void> {
    return this._http.delete<void>(`${this._baseUrl}/loans/${id}`);
  }

  getCategories(): Observable<Category[]> {
    return this._http.get<Category[]>(`${this._baseUrl}/categories`);
  }

  createCategory(payload: CreateCategoryInput): Observable<Category> {
    return this._http.post<Category>(`${this._baseUrl}/categories`, payload);
  }

  updateCategory(id: string, payload: CreateCategoryInput): Observable<Category> {
    return this._http.put<Category>(`${this._baseUrl}/categories/${id}`, payload);
  }

  deleteCategory(id: string, scope?: string): Observable<void> {
    const query = scope ? `?scope=${encodeURIComponent(scope)}` : '';
    return this._http.delete<void>(`${this._baseUrl}/categories/${id}${query}`);
  }

  getSettings(): Observable<UserSettings> {
    return this._http.get<UserSettings>(`${this._baseUrl}/settings`);
  }

  updateSettings(payload: UserSettings): Observable<UserSettings> {
    return this._http.put<UserSettings>(`${this._baseUrl}/settings`, payload);
  }

  changePassword(payload: PasswordChangePayload): Observable<{ message: string }> {
    return this._http.put<{ message: string }>(`${this._baseUrl}/settings/password`, payload);
  }

  testNotionConnection(token: string): Observable<NotionConnectionResponse> {
    return this._http.post<NotionConnectionResponse>(`${this._baseUrl}/integrations/notion/test`, {
      token,
    });
  }

  connectNotion(token: string): Observable<NotionConnectionResponse> {
    return this._http.post<NotionConnectionResponse>(
      `${this._baseUrl}/integrations/notion/connect`,
      { token },
    );
  }

  disconnectNotion(): Observable<NotionConnectionResponse> {
    return this._http.delete<NotionConnectionResponse>(`${this._baseUrl}/integrations/notion`);
  }

  listNotionDatabases(): Observable<NotionDatabasesResponse> {
    return this._http.post<NotionDatabasesResponse>(
      `${this._baseUrl}/integrations/notion/databases`,
      {},
    );
  }

  selectNotionDatabase(
    databaseId: string,
    databaseName?: string,
    entity: NotionEntity = 'transaction',
  ): Observable<{
    readonly databaseId: string;
    readonly databaseName?: string;
    readonly mappingCleared: boolean;
    readonly otherReleased?: boolean;
    readonly message: string;
  }> {
    return this._http.put<{
      readonly databaseId: string;
      readonly databaseName?: string;
      readonly mappingCleared: boolean;
      readonly otherReleased?: boolean;
      readonly message: string;
    }>(
      `${this._baseUrl}/integrations/notion/database`,
      { databaseId, databaseName },
      entityOptions(entity),
    );
  }

  getNotionDatabaseProperties(
    databaseId: string,
    entity: NotionEntity = 'transaction',
  ): Observable<NotionDatabasePropertiesResponse> {
    return this._http.get<NotionDatabasePropertiesResponse>(
      `${this._baseUrl}/integrations/notion/databases/${encodeURIComponent(databaseId)}/properties`,
      entityOptions(entity),
    );
  }

  saveNotionColumnMapping(
    mapping: NotionColumnMapping,
    entity: NotionEntity = 'transaction',
  ): Observable<{ readonly mapping: NotionColumnMapping; readonly message: string }> {
    return this._http.put<{ readonly mapping: NotionColumnMapping; readonly message: string }>(
      `${this._baseUrl}/integrations/notion/mapping`,
      mapping,
      entityOptions(entity),
    );
  }

  pullNotionSync(entity: NotionEntity = 'transaction'): Observable<{ message: string }> {
    return this._http.post<{ message: string }>(
      `${this._baseUrl}/sync/notion/pull`,
      {},
      entityOptions(entity),
    );
  }

  setNotionPush(
    enabled: boolean,
    entity: NotionEntity = 'transaction',
  ): Observable<{ enabled: boolean; message: string }> {
    return this._http.put<{ enabled: boolean; message: string }>(
      `${this._baseUrl}/integrations/notion/push`,
      { enabled },
      entityOptions(entity),
    );
  }

  compareNotionOutboxJob(jobId: number): Observable<NotionOutboxComparison> {
    return this._http.get<NotionOutboxComparison>(`${this._baseUrl}/sync/notion/outbox/${jobId}`);
  }

  retryNotionOutbox(): Observable<{ message: string }> {
    return this._http.post<{ message: string }>(`${this._baseUrl}/sync/notion/outbox/retry`, {});
  }

  resolveNotionConflict(jobId: number, choice: NotionChoice): Observable<{ message: string }> {
    return this._http.post<{ message: string }>(
      `${this._baseUrl}/sync/notion/outbox/${jobId}/resolve`,
      { choice },
    );
  }

  queueNotionIcons(): Observable<{ message: string }> {
    return this._http.post<{ message: string }>(`${this._baseUrl}/sync/notion/icons`, {});
  }

  getNotionNameDifferences(): Observable<NotionNameDifference[]> {
    return this._http.get<NotionNameDifference[]>(`${this._baseUrl}/sync/notion/names`);
  }

  applyNotionNames(
    choice: NotionChoice,
    items: readonly NotionNameDifference[],
  ): Observable<{ message: string }> {
    return this._http.post<{ message: string }>(`${this._baseUrl}/sync/notion/names`, {
      choice,
      items: items.map(({ transactionId, appTitle, notionTitle }) => ({
        transactionId,
        appTitle,
        notionTitle,
      })),
    });
  }
}
