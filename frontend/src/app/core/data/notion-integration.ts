import { HttpErrorResponse } from '@angular/common/http';
import { inject, Service } from '@angular/core';
import { firstValueFrom } from 'rxjs';
import {
  ApiClient,
  NotionConnectionResponse,
  NotionDatabasePropertiesResponse,
  NotionDatabasesResponse,
  resolveHttpErrorMessage,
} from '../http';
import { NotionColumnMapping, NotionEntity } from '../models';

export type NotionActionResult = NotionConnectionResponse;

/**
 * Communicates with the backend Notion integration endpoints.
 * Tokens are transmitted only in-flight and are never persisted in browser storage.
 */
@Service()
export class NotionIntegration {
  private readonly _api = inject(ApiClient);

  async testConnection(token: string): Promise<NotionActionResult> {
    const trimmed = token.trim();
    if (!trimmed) {
      return {
        ok: false,
        message: 'Informe o token de integração do Notion antes de testar.',
      };
    }

    try {
      return await firstValueFrom(this._api.testNotionConnection(trimmed));
    } catch (error: unknown) {
      return {
        ok: false,
        message:
          error instanceof HttpErrorResponse
            ? resolveHttpErrorMessage(error)
            : 'Não foi possível validar a conexão com o Notion.',
      };
    }
  }

  async connect(token: string): Promise<NotionActionResult> {
    const trimmed = token.trim();
    if (!trimmed) {
      return {
        ok: false,
        message: 'Informe o token de integração do Notion antes de conectar.',
      };
    }

    try {
      return await firstValueFrom(this._api.connectNotion(trimmed));
    } catch (error: unknown) {
      return {
        ok: false,
        message:
          error instanceof HttpErrorResponse
            ? resolveHttpErrorMessage(error)
            : 'Não foi possível conectar ao Notion.',
      };
    }
  }

  async disconnect(): Promise<NotionActionResult> {
    try {
      return await firstValueFrom(this._api.disconnectNotion());
    } catch (error: unknown) {
      return {
        ok: false,
        message:
          error instanceof HttpErrorResponse
            ? resolveHttpErrorMessage(error)
            : 'Não foi possível desconectar a integração com o Notion.',
      };
    }
  }

  async listDatabases(): Promise<NotionDatabasesResponse> {
    try {
      return await firstValueFrom(this._api.listNotionDatabases());
    } catch (error: unknown) {
      return {
        ok: false,
        message:
          error instanceof HttpErrorResponse
            ? resolveHttpErrorMessage(error)
            : 'Não foi possível listar as bases do Notion.',
        databases: [],
      };
    }
  }

  async selectDatabase(
    databaseId: string,
    databaseName?: string,
    entity: NotionEntity = 'transaction',
  ): Promise<
    NotionActionResult & { readonly mappingCleared?: boolean; readonly otherReleased?: boolean }
  > {
    try {
      const res = await firstValueFrom(
        this._api.selectNotionDatabase(databaseId, databaseName, entity),
      );
      return {
        ok: true,
        message: res.message,
        databaseName: res.databaseName,
        mappingCleared: res.mappingCleared,
        otherReleased: res.otherReleased,
      };
    } catch (error: unknown) {
      return {
        ok: false,
        message:
          error instanceof HttpErrorResponse
            ? resolveHttpErrorMessage(error)
            : 'Não foi possível salvar a base selecionada.',
      };
    }
  }

  async getDatabaseProperties(
    databaseId: string,
    entity: NotionEntity = 'transaction',
  ): Promise<NotionDatabasePropertiesResponse> {
    try {
      return await firstValueFrom(this._api.getNotionDatabaseProperties(databaseId, entity));
    } catch (error: unknown) {
      return {
        ok: false,
        message:
          error instanceof HttpErrorResponse
            ? resolveHttpErrorMessage(error)
            : 'Não foi possível carregar as colunas da base.',
        properties: [],
      };
    }
  }

  async saveColumnMapping(
    mapping: NotionColumnMapping,
    entity: NotionEntity = 'transaction',
  ): Promise<NotionActionResult & { readonly mapping?: NotionColumnMapping }> {
    try {
      const res = await firstValueFrom(this._api.saveNotionColumnMapping(mapping, entity));
      return {
        ok: true,
        message: res.message,
        mapping: res.mapping,
      };
    } catch (error: unknown) {
      return {
        ok: false,
        message:
          error instanceof HttpErrorResponse
            ? resolveHttpErrorMessage(error)
            : 'Não foi possível salvar o mapeamento de colunas.',
      };
    }
  }

  async syncNow(entity: NotionEntity = 'transaction'): Promise<NotionActionResult> {
    try {
      const response = await firstValueFrom(this._api.pullNotionSync(entity));
      return {
        ok: true,
        message: response.message || 'Sincronização concluída.',
      };
    } catch (error: unknown) {
      return {
        ok: false,
        message:
          error instanceof HttpErrorResponse
            ? resolveHttpErrorMessage(error)
            : 'Não foi possível sincronizar os dados do Notion.',
      };
    }
  }
}
