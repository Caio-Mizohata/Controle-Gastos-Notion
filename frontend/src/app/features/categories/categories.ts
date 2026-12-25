import { Component, computed, inject, signal } from '@angular/core';
import { NgIcon, provideIcons } from '@ng-icons/core';
import { lucidePencil, lucidePlus, lucideTag, lucideTrash2 } from '@ng-icons/lucide';
import { toast } from '@spartan-ng/brain/sonner';
import { HlmButtonImports } from '@spartan-ng/helm/button';
import { HlmCardImports } from '@spartan-ng/helm/card';
import { HlmEmptyImports } from '@spartan-ng/helm/empty';
import { HlmSkeletonImports } from '@spartan-ng/helm/skeleton';
import { CategoriesStore, LoansStore, SettingsStore, TransactionsStore } from '../../core/data';
import { CurrencyCentsPipe } from '../../core/format';
import { Category, CreateCategoryInput } from '../../core/models';
import { ConfirmDialog, LoadError, PageHeader } from '../../shared';
import { CategoryDialog } from './components/category-dialog';

interface CategoryRow {
  readonly category: Category;
  readonly totalCents: number;
  readonly count: number;
  /** Share of the group total, from 0 to 100. */
  readonly share: number;
}

interface CategoryGroup {
  readonly title: string;
  readonly countLabel: string;
  readonly rows: readonly CategoryRow[];
}

interface CategorizedAmount {
  readonly categoryId: string;
  readonly amountCents: number;
}

function rankCategories(
  categories: readonly Category[],
  entries: readonly CategorizedAmount[],
): readonly CategoryRow[] {
  const rows = categories.map((category) => {
    const own = entries.filter((entry) => entry.categoryId === category.id);
    const totalCents = own.reduce((sum, entry) => sum + entry.amountCents, 0);
    return { category, totalCents, count: own.length };
  });
  const groupTotal = rows.reduce((sum, row) => sum + row.totalCents, 0);

  return rows
    .map((row) => ({
      ...row,
      share: groupTotal > 0 ? Math.round((row.totalCents / groupTotal) * 100) : 0,
    }))
    .sort(
      (a, b) =>
        b.totalCents - a.totalCents || a.category.name.localeCompare(b.category.name, 'pt-BR'),
    );
}

@Component({
  selector: 'app-categories',
  imports: [
    NgIcon,
    HlmButtonImports,
    HlmCardImports,
    HlmEmptyImports,
    HlmSkeletonImports,
    CurrencyCentsPipe,
    ConfirmDialog,
    LoadError,
    PageHeader,
    CategoryDialog,
  ],
  providers: [provideIcons({ lucidePlus, lucideTag, lucidePencil, lucideTrash2 })],
  templateUrl: './categories.html',
})
export class Categories {
  protected readonly categoriesStore = inject(CategoriesStore);
  protected readonly transactionsStore = inject(TransactionsStore);
  protected readonly loansStore = inject(LoansStore);
  protected readonly settingsStore = inject(SettingsStore);

  protected readonly dialogOpen = signal(false);
  protected readonly pendingRemoval = signal<Category | null>(null);
  protected readonly editingCategory = signal<Category | null>(null);

  protected readonly groups = computed<readonly CategoryGroup[]>(() => {
    const categories = this.categoriesStore.transactionCategories();
    const transactions = this.transactionsStore.currentPeriodTransactions();
    const byType = (type: 'income' | 'expense') => transactions.filter((tx) => tx.type === type);

    return [
      {
        title: 'Despesas',
        countLabel: 'lançamento(s)',
        rows: rankCategories(
          categories.filter((category) => category.kind !== 'income'),
          byType('expense'),
        ),
      },
      {
        title: 'Receitas',
        countLabel: 'lançamento(s)',
        rows: rankCategories(
          categories.filter((category) => category.kind !== 'expense'),
          byType('income'),
        ),
      },
      {
        title: 'Empréstimos',
        countLabel: 'em aberto',
        rows: rankCategories(this.categoriesStore.loanCategories(), this.loansStore.openLoans()),
      },
    ];
  });

  protected openCreateDialog(): void {
    this.editingCategory.set(null);
    this.dialogOpen.set(true);
  }

  protected openEditDialog(category: Category): void {
    this.editingCategory.set(category);
    this.dialogOpen.set(true);
  }

  protected async handleSaved(event: { id?: string; payload: CreateCategoryInput }): Promise<void> {
    try {
      if (event.id) {
        await this.categoriesStore.update(event.id, event.payload);
        // Renaming changes the category id that the entries carry.
        if (event.payload.scope === 'loan') {
          this.loansStore.reload();
        } else {
          this.transactionsStore.reload();
        }
        toast.success('Alterações salvas.');
        return;
      }

      await this.categoriesStore.add(event.payload);
      toast.success('Categoria salva.');
    } catch {
      // Error toast is handled by apiErrorInterceptor.
    }
  }

  protected confirmRemoval(): void {
    const item = this.pendingRemoval();
    this.pendingRemoval.set(null);
    if (item) {
      void this.removeCategory(item);
    }
  }

  private async removeCategory(category: Category): Promise<void> {
    try {
      await this.categoriesStore.remove(category.id, category.scope);
      toast.success(`Categoria "${category.name}" excluída.`);
    } catch {
      // Error toast is handled by apiErrorInterceptor.
    }
  }
}
