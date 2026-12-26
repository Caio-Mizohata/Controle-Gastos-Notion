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
  /** Loans only. */
  readonly personPropertyId?: string | null;
  readonly statusPropertyId?: string | null;
  readonly paymentMethodPropertyId?: string | null;
}

/** Transactions and loans are sent to different Notion databases. */
export type NotionEntity = 'transaction' | 'loan';

/** The Notion database of one entity. */
export interface NotionBinding {
  readonly databaseId?: string;
  readonly databaseName?: string;
  readonly columnMapping?: NotionColumnMapping;
  readonly pushEnabled?: boolean;
}

export interface NotionIntegrationStatus {
  readonly connected: boolean;
  readonly workspaceName?: string;
  readonly databaseId?: string;
  readonly databaseName?: string;
  readonly lastSyncAt?: string;
  readonly statusMessage?: string;
  readonly columnMapping?: NotionColumnMapping;
  /** Edits made in the app are sent to Notion. */
  readonly pushEnabled?: boolean;
  readonly loans?: NotionBinding;
}

export interface NotionOutboxItem {
  readonly jobId: number;
  readonly entity?: NotionEntity;
  readonly operation: 'create' | 'update' | 'delete';
  readonly status: 'conflict' | 'failed';
  readonly title?: string;
  readonly error?: string;
  readonly updatedAt: string;
}

export interface NotionOutboxSummary {
  readonly pending: number;
  readonly paused: number;
  readonly failed: number;
  readonly conflicts: number;
  readonly lastSentAt?: string;
  readonly items: readonly NotionOutboxItem[];
}

export interface NotionVersion {
  readonly title: string;
  readonly date?: string;
  readonly amountCents: number;
  readonly type?: 'income' | 'expense';
  readonly bank?: string;
  readonly category?: string;
  /** Loans only. */
  readonly person?: string;
  readonly paid?: boolean;
}

export interface NotionOutboxComparison {
  readonly jobId: number;
  readonly operation: NotionOutboxItem['operation'];
  readonly error?: string;
  readonly app?: NotionVersion;
  readonly notion?: NotionVersion;
}

/** Which side is kept when the app and Notion disagree. */
export type NotionChoice = 'postgres_wins' | 'notion_wins';

export interface NotionNameDifference {
  readonly transactionId: number;
  readonly date: string;
  readonly amountCents: number;
  readonly appTitle: string;
  readonly notionTitle: string;
}

export interface UserSettings {
  readonly profile: UserProfile;
  readonly preferences: UserPreferences;
  readonly notion: NotionIntegrationStatus;
}
