import { httpResource } from '@angular/common/http';
import { computed, inject, Service, signal } from '@angular/core';
import { firstValueFrom } from 'rxjs';
import { Session } from '../auth/session';
import { formatIsoDateParts, getLastNPeriods, getPeriodRange } from '../format';
import { API_BASE_URL, ApiClient } from '../http';
import {
  NotionBinding,
  NotionEntity,
  NotionIntegrationStatus,
  UserPreferences,
  UserProfile,
  UserSettings,
} from '../models';

const EMPTY_SETTINGS: UserSettings = {
  profile: {
    name: '',
    email: '',
  },
  preferences: {
    currency: 'BRL',
    monthStartDay: 1,
  },
  notion: {
    connected: false,
  },
};

function getTodayIsoDate(): string {
  const now = new Date();
  return formatIsoDateParts(now.getFullYear(), now.getMonth() + 1, now.getDate());
}

@Service()
export class SettingsStore {
  private readonly _baseUrl = inject(API_BASE_URL);
  private readonly _session = inject(Session);
  private readonly _api = inject(ApiClient);
  private readonly _referenceDate = signal<string>(getTodayIsoDate());

  private readonly _resource = httpResource<UserSettings>(() =>
    this._session.authenticated() ? `${this._baseUrl}/settings` : undefined,
  );

  readonly settings = computed<UserSettings>(() =>
    this._resource.hasValue() ? this._resource.value() : EMPTY_SETTINGS,
  );
  readonly loading = computed(() => this._resource.isLoading());
  readonly error = computed(() => this._resource.error());
  readonly referenceDate = this._referenceDate.asReadonly();

  readonly monthStartDay = computed(() => this.settings().preferences.monthStartDay);

  readonly currentPeriod = computed(() =>
    getPeriodRange(this._referenceDate(), this.monthStartDay()),
  );

  readonly lastSixPeriods = computed(() =>
    getLastNPeriods(this._referenceDate(), 6, this.monthStartDay()),
  );

  reload(): void {
    this._resource.reload();
  }

  setReferenceDate(isoDate: string): void {
    this._referenceDate.set(isoDate);
  }

  async updateProfile(profile: UserProfile): Promise<UserSettings> {
    const next: UserSettings = { ...this.settings(), profile };
    const saved = await firstValueFrom(this._api.updateSettings(next));
    this._resource.set(saved);
    this._session.update({ name: saved.profile.name });
    return saved;
  }

  async updatePreferences(preferences: UserPreferences): Promise<UserSettings> {
    const clampedDay = Math.min(Math.max(Math.trunc(preferences.monthStartDay), 1), 28);
    const next: UserSettings = {
      ...this.settings(),
      preferences: { ...preferences, monthStartDay: clampedDay },
    };
    const saved = await firstValueFrom(this._api.updateSettings(next));
    this._resource.set(saved);
    return saved;
  }

  setNotionStatus(notion: NotionIntegrationStatus): void {
    const next: UserSettings = { ...this.settings(), notion };
    this._resource.set(next);
  }

  notionBinding(entity: NotionEntity): NotionBinding {
    const { notion } = this.settings();
    if (entity === 'loan') {
      return notion.loans ?? {};
    }
    const { databaseId, databaseName, columnMapping, pushEnabled } = notion;
    return { databaseId, databaseName, columnMapping, pushEnabled };
  }

  setNotionBinding(entity: NotionEntity, binding: NotionBinding): void {
    const { notion } = this.settings();
    this.setNotionStatus(
      entity === 'loan'
        ? { ...notion, loans: binding }
        : {
            ...notion,
            databaseId: binding.databaseId,
            databaseName: binding.databaseName,
            columnMapping: binding.columnMapping,
            pushEnabled: binding.pushEnabled,
          },
    );
  }

  async changePassword(currentPassword: string, newPassword: string): Promise<{ message: string }> {
    return firstValueFrom(this._api.changePassword({ currentPassword, newPassword }));
  }
}
