import { HttpClient } from '@angular/common/http';
import { inject, Service } from '@angular/core';
import { Observable } from 'rxjs';
import {
  Category,
  CreateCategoryInput,
  CreateLoanInput,
  CreateTransactionInput,
  Loan,
  NotionColumnMapping,
  NotionDatabaseSummary,
  NotionPropertyInfo,
  Transaction,
  UserSettings,
} from '../models';
import { API_BASE_URL } from './api-config';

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

export interface PasswordChangePayload {
  readonly currentPassword: string;
  readonly newPassword: string;
}

@Service()
export class ApiClient {
  private readonly _http = inject(HttpClient);
  private readonly _baseUrl = inject(API_BASE_URL);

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
  ): Observable<{
    readonly databaseId: string;
    readonly databaseName?: string;
    readonly mappingCleared: boolean;
    readonly message: string;
  }> {
    return this._http.put<{
      readonly databaseId: string;
      readonly databaseName?: string;
      readonly mappingCleared: boolean;
      readonly message: string;
    }>(`${this._baseUrl}/integrations/notion/database`, { databaseId, databaseName });
  }

  getNotionDatabaseProperties(databaseId: string): Observable<NotionDatabasePropertiesResponse> {
    return this._http.get<NotionDatabasePropertiesResponse>(
      `${this._baseUrl}/integrations/notion/databases/${encodeURIComponent(databaseId)}/properties`,
    );
  }

  saveNotionColumnMapping(
    mapping: NotionColumnMapping,
  ): Observable<{ readonly mapping: NotionColumnMapping; readonly message: string }> {
    return this._http.put<{ readonly mapping: NotionColumnMapping; readonly message: string }>(
      `${this._baseUrl}/integrations/notion/mapping`,
      mapping,
    );
  }

  pullNotionSync(): Observable<{ message: string }> {
    return this._http.post<{ message: string }>(`${this._baseUrl}/sync/notion/pull`, {});
  }
}
