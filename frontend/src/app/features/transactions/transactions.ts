import { Component, computed, inject, signal } from '@angular/core';
import { NgIcon, provideIcons } from '@ng-icons/core';
import { lucidePlus, lucideRotateCcw, lucideSearch } from '@ng-icons/lucide';
import { toast } from '@spartan-ng/brain/sonner';
import { HlmButtonImports } from '@spartan-ng/helm/button';
import { HlmCardImports } from '@spartan-ng/helm/card';
import { HlmInputImports } from '@spartan-ng/helm/input';
import { HlmNativeSelectImports } from '@spartan-ng/helm/native-select';
import { CategoriesStore, SettingsStore, TransactionsStore } from '../../core/data';
import { CurrencyCentsPipe, isDateInPeriod } from '../../core/format';
import { BANKS, CreateTransactionInput, Transaction } from '../../core/models';
import {
  ConfirmDialog,
  PageHeader,
  SummaryCard,
  TransactionDialog,
  TransactionsTable,
} from '../../shared';

@Component({
  selector: 'app-transactions',
  imports: [
    NgIcon,
    HlmButtonImports,
    HlmCardImports,
    HlmInputImports,
    HlmNativeSelectImports,
    CurrencyCentsPipe,
    ConfirmDialog,
    PageHeader,
    SummaryCard,
    TransactionsTable,
    TransactionDialog,
  ],
  providers: [provideIcons({ lucidePlus, lucideSearch, lucideRotateCcw })],
  templateUrl: './transactions.html',
})
export class Transactions {
  protected readonly transactionsStore = inject(TransactionsStore);
  protected readonly categoriesStore = inject(CategoriesStore);
  protected readonly settingsStore = inject(SettingsStore);

  protected readonly banks = BANKS;

  protected readonly searchQuery = signal('');
  protected readonly selectedPeriodKey = signal(this.settingsStore.currentPeriod().start);
  protected readonly selectedType = signal('all');
  protected readonly selectedCategoryId = signal('all');
  protected readonly selectedBank = signal('all');

  protected readonly dialogOpen = signal(false);
  protected readonly pendingRemoval = signal<Transaction | null>(null);
  protected readonly editingTransaction = signal<Transaction | null>(null);

  protected readonly periodOptions = computed(() =>
    [...this.settingsStore.lastSixPeriods()].reverse(),
  );

  protected readonly selectedPeriod = computed(() => {
    const key = this.selectedPeriodKey();
    if (key === 'all') {
      return null;
    }
    return this.periodOptions().find((p) => p.start === key) ?? this.settingsStore.currentPeriod();
  });

  protected readonly activePeriodLabel = computed(
    () => this.selectedPeriod()?.label ?? 'Todos os períodos',
  );

  protected readonly hasActiveFilters = computed(
    () =>
      this.searchQuery().trim().length > 0 ||
      this.selectedPeriodKey() !== this.settingsStore.currentPeriod().start ||
      this.selectedType() !== 'all' ||
      this.selectedCategoryId() !== 'all' ||
      this.selectedBank() !== 'all',
  );

  protected readonly filteredTransactions = computed(() => {
    const query = this.searchQuery().trim().toLowerCase();
    const period = this.selectedPeriod();
    const type = this.selectedType();
    const categoryId = this.selectedCategoryId();
    const bank = this.selectedBank();

    return this.transactionsStore.transactions().filter((tx) => {
      if (period && !isDateInPeriod(tx.date, period)) {
        return false;
      }
      if (type !== 'all' && tx.type !== type) {
        return false;
      }
      if (categoryId !== 'all' && tx.categoryId !== categoryId) {
        return false;
      }
      if (bank !== 'all' && tx.bank !== bank) {
        return false;
      }
      if (query && !tx.title.toLowerCase().includes(query)) {
        return false;
      }
      return true;
    });
  });

  protected readonly filteredIncomeCents = computed(() =>
    this.filteredTransactions()
      .filter((tx) => tx.type === 'income')
      .reduce((sum, tx) => sum + tx.amountCents, 0),
  );

  protected readonly filteredExpenseCents = computed(() =>
    this.filteredTransactions()
      .filter((tx) => tx.type === 'expense')
      .reduce((sum, tx) => sum + tx.amountCents, 0),
  );

  protected readonly filteredBalanceCents = computed(
    () => this.filteredIncomeCents() - this.filteredExpenseCents(),
  );

  protected readonly filteredIncomeCount = computed(
    () => this.filteredTransactions().filter((tx) => tx.type === 'income').length,
  );

  protected readonly filteredExpenseCount = computed(
    () => this.filteredTransactions().filter((tx) => tx.type === 'expense').length,
  );

  protected onSearchInput(event: Event): void {
    this.searchQuery.set((event.target as HTMLInputElement).value);
  }

  protected resetFilters(): void {
    this.searchQuery.set('');
    this.selectedPeriodKey.set(this.settingsStore.currentPeriod().start);
    this.selectedType.set('all');
    this.selectedCategoryId.set('all');
    this.selectedBank.set('all');
  }

  protected openCreateDialog(): void {
    this.editingTransaction.set(null);
    this.dialogOpen.set(true);
  }

  protected openEditDialog(transaction: Transaction): void {
    this.editingTransaction.set(transaction);
    this.dialogOpen.set(true);
  }

  protected async handleSaved(event: {
    id?: string;
    payload: CreateTransactionInput;
  }): Promise<void> {
    try {
      if (event.id) {
        await this.transactionsStore.update(event.id, event.payload);
        toast.success('Alterações salvas.');
        return;
      }

      await this.transactionsStore.add(event.payload);
      toast.success('Movimentação salva.');
    } catch {
      // Error toast is handled by apiErrorInterceptor.
    }
  }

  protected confirmRemoval(): void {
    const item = this.pendingRemoval();
    this.pendingRemoval.set(null);
    if (item) {
      void this.removeTransaction(item);
    }
  }

  private async removeTransaction(transaction: Transaction): Promise<void> {
    try {
      await this.transactionsStore.remove(transaction.id);
      toast.success(`Movimentação "${transaction.title}" excluída.`);
    } catch {
      // Error toast is handled by apiErrorInterceptor.
    }
  }
}
