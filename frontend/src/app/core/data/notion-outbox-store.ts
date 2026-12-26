import { httpResource } from '@angular/common/http';
import { computed, inject, Injector, linkedSignal, Service } from '@angular/core';
import { firstValueFrom } from 'rxjs';
import { Session } from '../auth/session';
import { API_BASE_URL, ApiClient } from '../http';
import {
  NotionChoice,
  NotionEntity,
  NotionNameDifference,
  NotionOutboxComparison,
  NotionOutboxSummary,
} from '../models';
import { CategoriesStore } from './categories-store';
import { DashboardStore } from './dashboard-store';
import { LoansStore } from './loans-store';
import { SettingsStore } from './settings-store';
import { TransactionsStore } from './transactions-store';

const EMPTY_OUTBOX: NotionOutboxSummary = {
  pending: 0,
  paused: 0,
  failed: 0,
  conflicts: 0,
  items: [],
};
const PAGE_SIZE = 20;
const MAX_ITEMS = 100;

/** Edits on their way from the app to Notion, and the decisions they need from the user. */
@Service()
export class NotionOutboxStore {
  private readonly _baseUrl = inject(API_BASE_URL);
  private readonly _session = inject(Session);
  private readonly _api = inject(ApiClient);
  private readonly _settings = inject(SettingsStore);
  private readonly _transactions = inject(TransactionsStore);
  private readonly _categories = inject(CategoriesStore);
  private readonly _dashboard = inject(DashboardStore);
  private readonly _injector = inject(Injector);

  private readonly _limit = linkedSignal<string | null, number>({
    source: this._session.userId,
    computation: () => PAGE_SIZE,
  });

  /** The queue is shared: one configured entity is enough to read it. */
  readonly queueAvailable = computed(
    () => this.isAvailable('transaction') || this.isAvailable('loan'),
  );
  readonly anyEnabled = computed(() => this.isEnabled('transaction') || this.isEnabled('loan'));

  private readonly _resource = httpResource<NotionOutboxSummary>(() =>
    this._session.authenticated() && this.queueAvailable()
      ? { url: `${this._baseUrl}/sync/notion/outbox`, params: { limit: this._limit() } }
      : undefined,
  );

  readonly summary = computed<NotionOutboxSummary>(() =>
    this._resource.hasValue() ? this._resource.value() : EMPTY_OUTBOX,
  );
  readonly loading = computed(() => this._resource.isLoading());
  readonly error = computed(() => this._resource.error());
  readonly hasMore = computed(() => {
    const { items, conflicts, failed } = this.summary();
    return items.length < conflicts + failed && this._limit() < MAX_ITEMS;
  });

  reload(): void {
    this._resource.reload();
  }

  showMore(): void {
    this._limit.update((limit) => Math.min(limit + PAGE_SIZE, MAX_ITEMS));
  }

  /** Token, database and mapping of the entity are configured. */
  isAvailable(entity: NotionEntity): boolean {
    const { databaseId, columnMapping } = this._settings.notionBinding(entity);
    return (
      this._settings.settings().notion.connected && Boolean(databaseId) && Boolean(columnMapping)
    );
  }

  isEnabled(entity: NotionEntity): boolean {
    return Boolean(this._settings.notionBinding(entity).pushEnabled);
  }

  async setEnabled(enabled: boolean, entity: NotionEntity): Promise<string> {
    const result = await firstValueFrom(this._api.setNotionPush(enabled, entity));
    this._settings.setNotionBinding(entity, {
      ...this._settings.notionBinding(entity),
      pushEnabled: result.enabled,
    });
    this.reload();
    return result.message;
  }

  async retry(): Promise<string> {
    const { message } = await firstValueFrom(this._api.retryNotionOutbox());
    this.reload();
    return message;
  }

  compare(jobId: number): Promise<NotionOutboxComparison> {
    return firstValueFrom(this._api.compareNotionOutboxJob(jobId));
  }

  async resolve(jobId: number, choice: NotionChoice): Promise<string> {
    const { message } = await firstValueFrom(this._api.resolveNotionConflict(jobId, choice));
    this._refresh(choice);
    return message;
  }

  async queueIcons(): Promise<string> {
    const { message } = await firstValueFrom(this._api.queueNotionIcons());
    this.reload();
    return message;
  }

  listNameDifferences(): Promise<NotionNameDifference[]> {
    return firstValueFrom(this._api.getNotionNameDifferences());
  }

  async applyNames(
    choice: NotionChoice,
    items: readonly NotionNameDifference[],
  ): Promise<string> {
    const { message } = await firstValueFrom(this._api.applyNotionNames(choice, items));
    this._refresh(choice);
    return message;
  }

  private _refresh(choice: NotionChoice): void {
    this.reload();
    if (choice === 'notion_wins') {
      this._transactions.reload();
      // Resolved here so that opening the settings does not fetch the loans.
      this._injector.get(LoansStore).reload();
      this._categories.reload();
      this._dashboard.reload();
    }
  }
}
