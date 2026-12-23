export interface UserProfile {
  readonly name: string;
  readonly email: string;
}

export interface UserPreferences {
  readonly currency: 'BRL';
  /** Day of month (1-28) when the financial period starts. */
  readonly monthStartDay: number;
}

export interface NotionDatabaseSummary {
  readonly id: string;
  readonly title: string;
}

export interface NotionPropertyInfo {
  readonly id: string;
  readonly name: string;
  readonly type: string;
  readonly options: readonly string[];
}

export interface NotionColumnMapping {
  readonly descriptionPropertyId: string;
  readonly datePropertyId: string;
  readonly amountPropertyId: string;
  readonly typePropertyId?: string | null;
  readonly bankPropertyId?: string | null;
  readonly categoryPropertyId?: string | null;
  readonly incomeTypeValues?: readonly string[] | null;
}

export interface NotionIntegrationStatus {
  readonly connected: boolean;
  readonly workspaceName?: string;
  readonly databaseId?: string;
  readonly databaseName?: string;
  readonly lastSyncAt?: string;
  readonly statusMessage?: string;
  readonly columnMapping?: NotionColumnMapping;
}

export interface UserSettings {
  readonly profile: UserProfile;
  readonly preferences: UserPreferences;
  readonly notion: NotionIntegrationStatus;
}
