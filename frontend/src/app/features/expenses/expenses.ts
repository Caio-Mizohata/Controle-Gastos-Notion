import { Component, computed, inject, signal } from '@angular/core';
import { NgIcon, provideIcons } from '@ng-icons/core';
import { lucidePlus } from '@ng-icons/lucide';
import { toast } from '@spartan-ng/brain/sonner';
import { HlmButtonImports } from '@spartan-ng/helm/button';
import { HlmCardImports } from '@spartan-ng/helm/card';
import { HlmNativeSelectImports } from '@spartan-ng/helm/native-select';
import { CategoriesStore, SettingsStore, TransactionsStore } from '../../core/data';
import { CurrencyCentsPipe, formatCurrency, isDateInPeriod } from '../../core/format';
import { CreateTransactionInput, Transaction } from '../../core/models';
import {
  ConfirmDialog,
  PageHeader,
  SummaryCard,
  TransactionDialog,
  TransactionsTable,
} from '../../shared';

@Component({
  selector: 'app-expenses',
  imports: [
    NgIcon,
    HlmButtonImports,
    HlmCardImports,
    HlmNativeSelectImports,
    CurrencyCentsPipe,
    ConfirmDialog,
    PageHeader,
    SummaryCard,
    TransactionsTable,
    TransactionDialog,
  ],
  providers: [provideIcons({ lucidePlus })],
  templateUrl: './expenses.html',
})
export class Expenses {
  protected readonly transactionsStore = inject(TransactionsStore);
  protected readonly categoriesStore = inject(CategoriesStore);
  protected readonly settingsStore = inject(SettingsStore);

  protected readonly selectedPeriodKey = signal(this.settingsStore.currentPeriod().start);
  protected readonly dialogOpen = signal(false);
  protected readonly pendingRemoval = signal<Transaction | null>(null);
  protected readonly editingTransaction = signal<Transaction | null>(null);

  protected readonly periodOptions = computed(() =>
    [...this.settingsStore.lastSixPeriods()].reverse(),
  );

  protected readonly topCategoryName = computed(
    () => this.transactionsStore.topExpenseCategory()?.category.name ?? 'Sem despesas',
  );

  protected readonly topCategorySubtitle = computed(() => {
    const top = this.transactionsStore.topExpenseCategory();
    if (!top) {
      return 'Nenhum gasto no período';
    }
    const pct = top.percentage.toFixed(1).replace('.', ',');
    return `${formatCurrency(top.totalCents)} (${pct}% do total)`;
  });

  protected readonly expenseTransactions = computed(() => {
    const key = this.selectedPeriodKey();
    const period =
      key === 'all'
        ? null
        : (this.periodOptions().find((p) => p.start === key) ?? this.settingsStore.currentPeriod());

    return this.transactionsStore.transactions().filter((tx) => {
      if (tx.type !== 'expense') {
        return false;
      }
      if (period && !isDateInPeriod(tx.date, period)) {
        return false;
      }
      return true;
    });
  });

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
      toast.success('Despesa salva.');
    } catch {
      // Error toast is handled by apiErrorInterceptor.
    }
  }

  protected confirmRemoval(): void {
    const item = this.pendingRemoval();
    this.pendingRemoval.set(null);
    if (item) {
      void this.removeExpense(item);
    }
  }

  private async removeExpense(transaction: Transaction): Promise<void> {
    try {
      await this.transactionsStore.remove(transaction.id);
      toast.success(`Despesa "${transaction.title}" excluída.`);
    } catch {
      // Error toast is handled by apiErrorInterceptor.
    }
  }
}
