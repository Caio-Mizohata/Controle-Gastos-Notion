import {
  Component,
  computed,
  DestroyRef,
  effect,
  inject,
  Injector,
  linkedSignal,
  signal,
} from '@angular/core';
import { email, form, FormField, minLength, required, submit, validate } from '@angular/forms/signals';
import { Router } from '@angular/router';
import { NgIcon, provideIcons } from '@ng-icons/core';
import { lucideChevronLeft, lucideChevronRight, lucideRefreshCw } from '@ng-icons/lucide';
import { HlmBadgeImports } from '@spartan-ng/helm/badge';
import { HlmButtonImports } from '@spartan-ng/helm/button';
import { HlmCardImports } from '@spartan-ng/helm/card';
import { HlmFieldImports } from '@spartan-ng/helm/field';
import { HlmInputImports } from '@spartan-ng/helm/input';
import { HlmNativeSelectImports } from '@spartan-ng/helm/native-select';
import { HlmSpinnerImports } from '@spartan-ng/helm/spinner';
import { HlmToggleGroupImports } from '@spartan-ng/helm/toggle-group';
import {
  AuthStore,
  CategoriesStore,
  DashboardStore,
  LoansStore,
  NotionIntegration,
  SettingsStore,
  TransactionsStore,
} from '../../core/data';
import { IsoDatePipe } from '../../core/format';
import {
  NotionColumnMapping,
  NotionDatabaseSummary,
  NotionEntity,
  NotionPropertyInfo,
} from '../../core/models';
import { NoticeDialog, PageHeader } from '../../shared';
import { NotionPush } from './components/notion-push';

interface DesktopUpdateStatus {
  readonly state: 'idle' | 'checking' | 'available' | 'not-available' | 'downloading' | 'downloaded' | 'error';
  readonly version?: string;
  readonly percent?: number;
  readonly message?: string;
  /** The app cannot install the update itself (macOS): the user downloads it. */
  readonly manual?: boolean;
}

interface DesktopBridge {
  readonly isElectron: boolean;
  readonly platform: string;
  getVersion?(): Promise<string>;
  checkForUpdates?(): Promise<{ readonly ok: boolean; readonly message?: string }>;
  downloadUpdate?(): Promise<{ readonly ok: boolean; readonly message?: string }>;
  installUpdate?(): void;
  onUpdateStatus?(callback: (status: DesktopUpdateStatus) => void): () => void;
}

const EMPTY_MAPPING: NotionColumnMapping = {
  descriptionPropertyId: '',
  datePropertyId: '',
  amountPropertyId: '',
};

@Component({
  selector: 'app-settings',
  imports: [
    FormField,
    NgIcon,
    HlmCardImports,
    HlmFieldImports,
    HlmInputImports,
    HlmNativeSelectImports,
    HlmButtonImports,
    HlmBadgeImports,
    HlmSpinnerImports,
    HlmToggleGroupImports,
    IsoDatePipe,
    PageHeader,
    NoticeDialog,
    NotionPush,
  ],
  providers: [provideIcons({ lucideChevronLeft, lucideChevronRight, lucideRefreshCw })],
  templateUrl: './settings.html',
})
export class Settings {
  protected readonly settingsStore = inject(SettingsStore);
  protected readonly auth = inject(AuthStore);
  private readonly _router = inject(Router);
  private readonly _notionIntegration = inject(NotionIntegration);
  private readonly _transactionsStore = inject(TransactionsStore);
  private readonly _categoriesStore = inject(CategoriesStore);
  private readonly _dashboardStore = inject(DashboardStore);
  private readonly _injector = inject(Injector);
  private readonly _destroyRef = inject(DestroyRef);

  private readonly _desktop = (globalThis as { desktop?: DesktopBridge }).desktop;
  protected readonly isDesktop = Boolean(this._desktop?.isElectron);
  protected readonly appVersion = signal('');
  protected readonly updateStatus = signal<DesktopUpdateStatus>({ state: 'idle' });

  protected readonly String = String;
  protected readonly monthDays = Array.from({ length: 28 }, (_, i) => i + 1);
  protected readonly carouselSlides = ['Perfil', 'Preferências', 'Segurança'] as const;
  protected readonly activeSlide = signal(0);

  // Perfil
  protected readonly profileSubmitted = signal(false);
  protected readonly profileModel = signal({
    name: this.settingsStore.settings().profile.name,
  });
  protected readonly profileForm = form(this.profileModel, (s) => {
    required(s.name, { message: 'Informe seu nome.' });
  });

  // Preferências
  protected readonly monthStartDayDraft = signal(
    this.settingsStore.settings().preferences.monthStartDay,
  );

  // Segurança
  protected readonly passwordSubmitted = signal(false);
  protected readonly passwordModel = signal({
    currentPassword: '',
    newPassword: '',
    confirmPassword: '',
  });
  protected readonly passwordForm = form(this.passwordModel, (s) => {
    required(s.currentPassword, { message: 'Informe a senha atual.' });
    required(s.newPassword, { message: 'Informe a nova senha.' });
    minLength(s.newPassword, 8, { message: 'A nova senha deve ter pelo menos 8 caracteres.' });
    required(s.confirmPassword, { message: 'Confirme a nova senha.' });
    validate(s.confirmPassword, ({ value, valueOf }) =>
      value() === valueOf(s.newPassword)
        ? undefined
        : { kind: 'mismatch', message: 'As senhas não coincidem.' },
    );
  });

  protected readonly emailSubmitted = signal(false);
  protected readonly emailModel = signal({ newEmail: '', currentPassword: '' });
  protected readonly emailForm = form(this.emailModel, (s) => {
    required(s.newEmail, { message: 'Informe o novo e-mail.' });
    email(s.newEmail, { message: 'Informe um e-mail válido.' });
    required(s.currentPassword, { message: 'Informe a senha atual.' });
  });
  protected readonly signingOutAll = signal(false);

  // Notion (token mantido apenas em memória durante o envio e limpo após conectar)
  protected readonly notionToken = signal('');
  protected readonly testingNotion = signal(false);
  protected readonly connectingNotion = signal(false);
  protected readonly syncingNotion = signal(false);
  protected readonly loadingDatabases = signal(false);
  protected readonly savingDatabase = signal(false);
  protected readonly loadingProperties = signal(false);
  protected readonly savingMapping = signal(false);

  protected readonly notionDatabases = signal<readonly NotionDatabaseSummary[]>([]);

  /** Everything below the choice (base, columns, import and sending) is about this entity. */
  protected readonly notionEntity = signal<NotionEntity>('transaction');
  protected readonly notionBinding = computed(() =>
    this.settingsStore.notionBinding(this.notionEntity()),
  );
  /** Belongs to the other entity: choosing it moves it. */
  protected readonly otherDatabaseId = computed(
    () =>
      this.settingsStore.notionBinding(this.notionEntity() === 'loan' ? 'transaction' : 'loan')
        .databaseId,
  );
  private readonly _defaultDatabaseId = computed(
    () =>
      this.notionBinding().databaseId ??
      this.notionDatabases().find((db) => db.id !== this.otherDatabaseId())?.id ??
      '',
  );
  protected readonly selectedDatabaseId = linkedSignal(() => this._defaultDatabaseId());
  protected readonly notionProperties = signal<readonly NotionPropertyInfo[]>([]);

  protected readonly mapDescriptionId = signal('');
  protected readonly mapDateId = signal('');
  protected readonly mapAmountId = signal('');
  protected readonly mapTypeId = signal('');
  protected readonly mapBankId = signal('');
  protected readonly mapCategoryId = signal('');
  protected readonly mapPersonId = signal('');
  protected readonly mapStatusId = signal('');
  protected readonly mapPaymentMethodId = signal('');
  protected readonly incomeTypeValuesText = signal('Receita, Entrada, Income');

  protected readonly descriptionColumns = computed(() =>
    this.notionProperties().filter((p) => p.type === 'title' || p.type === 'rich_text'),
  );
  protected readonly dateColumns = computed(() =>
    this.notionProperties().filter((p) => p.type === 'date'),
  );
  protected readonly amountColumns = computed(() =>
    this.notionProperties().filter((p) => p.type === 'number'),
  );
  protected readonly textSelectColumns = computed(() =>
    this.notionProperties().filter(
      (p) =>
        p.type === 'select' ||
        p.type === 'status' ||
        p.type === 'multi_select' ||
        p.type === 'rich_text',
    ),
  );
  protected readonly statusColumns = computed(() =>
    this.notionProperties().filter(
      (p) => p.type === 'checkbox' || this.textSelectColumns().includes(p),
    ),
  );

  // Aviso com botão OK
  protected readonly noticeOpen = signal(false);
  protected readonly noticeTitle = signal('');
  protected readonly noticeMessage = signal('');
  protected readonly noticeVariant = signal<'success' | 'error'>('success');

  constructor() {
    effect(() => {
      const current = this.settingsStore.settings();
      this.profileModel.set({
        name: current.profile.name,
      });
      this.monthStartDayDraft.set(current.preferences.monthStartDay);
    });

    // Apart from the one above, so that changing the entity keeps what was typed in the profile.
    effect(() => {
      const { columnMapping } = this.notionBinding();
      if (columnMapping) {
        this._applyMappingDraft(columnMapping);
      }
    });

    if (this._desktop?.isElectron) {
      void this._desktop.getVersion?.().then((v) => this.appVersion.set(v));
      const unsubscribe = this._desktop.onUpdateStatus?.((status) => this.updateStatus.set(status));
      if (unsubscribe) {
        this._destroyRef.onDestroy(unsubscribe);
      }
    }
  }

  protected selectSlide(index: number): void {
    this.activeSlide.set(index);
  }

  protected previousSlide(): void {
    this.activeSlide.update(
      (index) => (index - 1 + this.carouselSlides.length) % this.carouselSlides.length,
    );
  }

  protected nextSlide(): void {
    this.activeSlide.update((index) => (index + 1) % this.carouselSlides.length);
  }

  protected saveProfile(event: Event): void {
    event.preventDefault();
    this.profileSubmitted.set(true);

    submit(this.profileForm, async () => {
      const value = this.profileModel();
      try {
        await this.settingsStore.updateProfile({
          name: value.name.trim(),
          email: this.settingsStore.settings().profile.email,
        });
        this.profileSubmitted.set(false);
        this._openNotice('Alterações salvas', 'Os dados do perfil foram atualizados.', 'success');
      } catch {
        // Error toast is handled by apiErrorInterceptor.
      }
    });
  }

  protected onMonthStartChange(value: string | null | undefined): void {
    const parsed = Number.parseInt(value ?? '1', 10);
    if (!Number.isNaN(parsed)) {
      this.monthStartDayDraft.set(parsed);
    }
  }

  protected async savePreferences(event: Event): Promise<void> {
    event.preventDefault();
    try {
      await this.settingsStore.updatePreferences({
        currency: 'BRL',
        monthStartDay: this.monthStartDayDraft(),
      });
      this._openNotice(
        'Alterações salvas',
        'As preferências de período foram atualizadas em todo o aplicativo.',
        'success',
      );
    } catch {
      // Error toast is handled by apiErrorInterceptor.
    }
  }

  protected changePassword(event: Event): void {
    event.preventDefault();
    this.passwordSubmitted.set(true);

    submit(this.passwordForm, async () => {
      const value = this.passwordModel();
      try {
        const res = await this.settingsStore.changePassword(
          value.currentPassword,
          value.newPassword,
        );
        this.passwordModel.set({
          currentPassword: '',
          newPassword: '',
          confirmPassword: '',
        });
        this.passwordForm().reset();
        this.passwordSubmitted.set(false);
        this._openNotice(
          'Senha alterada',
          res.message || 'Sua senha de acesso foi atualizada.',
          'success',
        );
      } catch {
        // Error toast is handled by apiErrorInterceptor.
      }
    });
  }

  protected changeEmail(event: Event): void {
    event.preventDefault();
    this.emailSubmitted.set(true);

    submit(this.emailForm, async () => {
      const value = this.emailModel();
      try {
        await this.auth.changeEmail(value.currentPassword, value.newEmail.trim());
        this.emailModel.set({ newEmail: '', currentPassword: '' });
        this.emailForm().reset();
        this.emailSubmitted.set(false);
        this._openNotice('E-mail alterado', 'Use o novo e-mail no próximo acesso.', 'success');
      } catch {
        // Error toast is handled by apiErrorInterceptor.
      }
    });
  }

  protected async signOutEverywhere(): Promise<void> {
    this.signingOutAll.set(true);
    try {
      await this.auth.logoutAll();
      await this._router.navigateByUrl('/login');
    } catch {
      // Error toast is handled by apiErrorInterceptor; the session is still active.
    } finally {
      this.signingOutAll.set(false);
    }
  }

  protected onNotionTokenInput(event: Event): void {
    this.notionToken.set((event.target as HTMLInputElement).value);
  }

  protected async testNotionConnection(): Promise<void> {
    this.testingNotion.set(true);
    try {
      const result = await this._notionIntegration.testConnection(this.notionToken());
      this._openNotice(
        result.ok ? 'Conexão validada' : 'Falha na conexão',
        result.message,
        result.ok ? 'success' : 'error',
      );
    } finally {
      this.testingNotion.set(false);
    }
  }

  protected async connectNotion(): Promise<void> {
    this.connectingNotion.set(true);
    try {
      const result = await this._notionIntegration.connect(this.notionToken());
      if (result.ok) {
        this.notionToken.set('');
        this.settingsStore.setNotionStatus({
          connected: true,
          workspaceName: result.workspaceName,
          databaseName: result.databaseName,
          statusMessage: result.message,
        });
        this._openNotice('Notion conectado', result.message, 'success');
      } else {
        this._openNotice('Falha na conexão', result.message, 'error');
      }
    } finally {
      this.connectingNotion.set(false);
    }
  }

  protected onNotionEntityChange(value: unknown): void {
    if ((value !== 'transaction' && value !== 'loan') || value === this.notionEntity()) {
      return;
    }
    this.notionEntity.set(value);
    this.notionProperties.set([]);
    this._applyMappingDraft(EMPTY_MAPPING);
  }

  protected async syncNotion(): Promise<void> {
    const entity = this.notionEntity();
    this.syncingNotion.set(true);
    try {
      const result = await this._notionIntegration.syncNow(entity);
      if (result.ok) {
        if (entity === 'loan') {
          // Resolved here so that opening the settings does not fetch the loans.
          this._injector.get(LoansStore).reload();
        } else {
          this._transactionsStore.reload();
          this._dashboardStore.reload();
        }
        this._categoriesStore.reload();
        this.settingsStore.reload();
        this._openNotice('Sincronização concluída', result.message, 'success');
      } else {
        this._openNotice('Falha na sincronização', result.message, 'error');
      }
    } finally {
      this.syncingNotion.set(false);
    }
  }

  protected async disconnectNotion(): Promise<void> {
    const result = await this._notionIntegration.disconnect();
    if (result.ok) {
      this.notionToken.set('');
      this.notionDatabases.set([]);
      this.selectedDatabaseId.set('');
      this.notionProperties.set([]);
      this.settingsStore.setNotionStatus({ connected: false });
      this._openNotice('Alterações salvas', result.message, 'success');
    } else {
      this._openNotice('Falha ao desconectar', result.message, 'error');
    }
  }

  protected async loadNotionDatabases(): Promise<void> {
    this.loadingDatabases.set(true);
    try {
      const result = await this._notionIntegration.listDatabases();
      if (result.ok) {
        this.notionDatabases.set(result.databases);
      } else {
        this._openNotice('Falha ao listar bases', result.message, 'error');
      }
    } finally {
      this.loadingDatabases.set(false);
    }
  }

  protected onDatabaseChange(value: string | null | undefined): void {
    this.selectedDatabaseId.set(value ?? '');
  }

  protected async saveNotionDatabase(): Promise<void> {
    const id = this.selectedDatabaseId().trim();
    if (!id) {
      this._openNotice('Base obrigatória', 'Selecione uma base do Notion.', 'error');
      return;
    }

    const db = this.notionDatabases().find((d) => d.id === id);
    const entity = this.notionEntity();
    this.savingDatabase.set(true);
    try {
      const result = await this._notionIntegration.selectDatabase(id, db?.title, entity);
      if (result.ok) {
        if (result.otherReleased) {
          this.settingsStore.setNotionBinding(entity === 'loan' ? 'transaction' : 'loan', {});
        }
        const current = this.settingsStore.notionBinding(entity);
        this.settingsStore.setNotionBinding(entity, {
          databaseId: id,
          databaseName: db?.title ?? current.databaseName,
          columnMapping: result.mappingCleared ? undefined : current.columnMapping,
          pushEnabled: result.mappingCleared ? false : current.pushEnabled,
        });
        await this.loadNotionProperties(id);
        this._openNotice('Base selecionada', result.message, 'success');
      } else {
        this._openNotice('Falha ao salvar base', result.message, 'error');
      }
    } finally {
      this.savingDatabase.set(false);
    }
  }

  protected async loadNotionProperties(databaseId?: string): Promise<void> {
    const id = (databaseId ?? this.selectedDatabaseId()).trim();
    if (!id) {
      this._openNotice('Selecione uma base', 'Escolha uma base do Notion antes de mapear as colunas.', 'error');
      return;
    }

    this.loadingProperties.set(true);
    try {
      const result = await this._notionIntegration.getDatabaseProperties(
        id,
        this.notionEntity(),
      );
      if (result.ok) {
        this.notionProperties.set(result.properties);
        const saved = this.notionBinding().columnMapping;
        if (saved) {
          this._applyMappingDraft(saved);
        } else if (result.suggestedMapping) {
          this._applyMappingDraft(result.suggestedMapping);
        }
      } else {
        this._openNotice('Falha ao ler colunas', result.message, 'error');
      }
    } finally {
      this.loadingProperties.set(false);
    }
  }

  protected onIncomeValuesInput(event: Event): void {
    this.incomeTypeValuesText.set((event.target as HTMLInputElement).value);
  }

  protected async saveNotionMapping(): Promise<void> {
    const incomeValues = this.incomeTypeValuesText()
      .split(',')
      .map((v) => v.trim())
      .filter((v) => v.length > 0);

    const entity = this.notionEntity();
    const payload: NotionColumnMapping = {
      descriptionPropertyId: this.mapDescriptionId(),
      datePropertyId: this.mapDateId(),
      amountPropertyId: this.mapAmountId(),
      bankPropertyId: this.mapBankId() || null,
      categoryPropertyId: this.mapCategoryId() || null,
      ...(entity === 'loan'
        ? {
            personPropertyId: this.mapPersonId() || null,
            statusPropertyId: this.mapStatusId() || null,
            paymentMethodPropertyId: this.mapPaymentMethodId() || null,
          }
        : {
            typePropertyId: this.mapTypeId() || null,
            incomeTypeValues: incomeValues.length > 0 ? incomeValues : null,
          }),
    };

    this.savingMapping.set(true);
    try {
      const result = await this._notionIntegration.saveColumnMapping(payload, entity);
      if (result.ok) {
        this.settingsStore.setNotionBinding(entity, {
          ...this.settingsStore.notionBinding(entity),
          columnMapping: result.mapping ?? payload,
        });
        this._openNotice('Mapeamento salvo', result.message, 'success');
      } else {
        this._openNotice('Falha ao salvar mapeamento', result.message, 'error');
      }
    } finally {
      this.savingMapping.set(false);
    }
  }

  private _applyMappingDraft(mapping: NotionColumnMapping): void {
    this.mapDescriptionId.set(mapping.descriptionPropertyId ?? '');
    this.mapDateId.set(mapping.datePropertyId ?? '');
    this.mapAmountId.set(mapping.amountPropertyId ?? '');
    this.mapTypeId.set(mapping.typePropertyId ?? '');
    this.mapBankId.set(mapping.bankPropertyId ?? '');
    this.mapCategoryId.set(mapping.categoryPropertyId ?? '');
    this.mapPersonId.set(mapping.personPropertyId ?? '');
    this.mapStatusId.set(mapping.statusPropertyId ?? '');
    this.mapPaymentMethodId.set(mapping.paymentMethodPropertyId ?? '');
    if (mapping.incomeTypeValues && mapping.incomeTypeValues.length > 0) {
      this.incomeTypeValuesText.set(mapping.incomeTypeValues.join(', '));
    }
  }

  protected async checkForUpdates(): Promise<void> {
    if (!this._desktop?.checkForUpdates) return;
    this.updateStatus.set({ state: 'checking' });
    const res = await this._desktop.checkForUpdates();
    if (!res.ok) {
      this.updateStatus.set({
        state: 'error',
        message: res.message || 'Não foi possível verificar atualizações.',
      });
    }
  }

  protected async downloadUpdate(): Promise<void> {
    if (!this._desktop?.downloadUpdate) return;
    if (!this.updateStatus().manual) {
      this.updateStatus.set({ state: 'downloading', percent: 0 });
    }
    const res = await this._desktop.downloadUpdate();
    if (!res.ok) {
      this.updateStatus.set({
        state: 'error',
        message: res.message || 'Não foi possível baixar a atualização.',
      });
    }
  }

  protected installUpdate(): void {
    this._desktop?.installUpdate?.();
  }

  private _openNotice(title: string, message: string, variant: 'success' | 'error'): void {
    this.noticeTitle.set(title);
    this.noticeMessage.set(message);
    this.noticeVariant.set(variant);
    this.noticeOpen.set(true);
  }
}
