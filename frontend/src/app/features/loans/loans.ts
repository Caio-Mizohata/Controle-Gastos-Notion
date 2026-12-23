import { Component, computed, inject, signal } from '@angular/core';
import { NgIcon, provideIcons } from '@ng-icons/core';
import {
  lucideCheck,
  lucideHandshake,
  lucidePencil,
  lucidePlus,
  lucideRotateCcw,
  lucideSearch,
  lucideTrash2,
  lucideUndo2,
} from '@ng-icons/lucide';
import { toast } from '@spartan-ng/brain/sonner';
import { HlmBadgeImports } from '@spartan-ng/helm/badge';
import { HlmButtonImports } from '@spartan-ng/helm/button';
import { HlmCardImports } from '@spartan-ng/helm/card';
import { HlmEmptyImports } from '@spartan-ng/helm/empty';
import { HlmInputImports } from '@spartan-ng/helm/input';
import { HlmNativeSelectImports } from '@spartan-ng/helm/native-select';
import { HlmTableImports } from '@spartan-ng/helm/table';
import { CategoriesStore, LoansStore, PersonLoanTotal, SettingsStore } from '../../core/data';
import { CurrencyCentsPipe, isDateInPeriod, IsoDatePipe } from '../../core/format';
import { BANKS, CreateLoanInput, Loan, PAYMENT_METHOD_LABELS } from '../../core/models';
import { ConfirmDialog, LoadError, PageHeader, SummaryCard } from '../../shared';
import { LoanDialog } from './components/loan-dialog';

@Component({
  selector: 'app-loans',
  imports: [
    NgIcon,
    HlmButtonImports,
    HlmCardImports,
    HlmInputImports,
    HlmNativeSelectImports,
    HlmTableImports,
    HlmBadgeImports,
    HlmEmptyImports,
    CurrencyCentsPipe,
    IsoDatePipe,
    ConfirmDialog,
    LoadError,
    PageHeader,
    SummaryCard,
    LoanDialog,
  ],
  providers: [
    provideIcons({
      lucidePlus,
      lucideSearch,
      lucideRotateCcw,
      lucideHandshake,
      lucideCheck,
      lucideUndo2,
      lucidePencil,
      lucideTrash2,
    }),
  ],
  templateUrl: './loans.html',
})
export class Loans {
  protected readonly loansStore = inject(LoansStore);
  protected readonly categoriesStore = inject(CategoriesStore);
  protected readonly settingsStore = inject(SettingsStore);

  protected readonly banks = BANKS;
  protected readonly paymentMethodLabels = PAYMENT_METHOD_LABELS;

  protected readonly searchQuery = signal('');
  protected readonly selectedPeriodKey = signal('all');
  protected readonly selectedPerson = signal('all');
  protected readonly selectedStatus = signal('all');
  protected readonly selectedBank = signal('all');

  protected readonly dialogOpen = signal(false);
  protected readonly pendingRemoval = signal<Loan | null>(null);
  protected readonly editingLoan = signal<Loan | null>(null);

  protected readonly periodOptions = computed(() =>
    [...this.settingsStore.lastSixPeriods()].reverse(),
  );

  protected readonly hasActiveFilters = computed(
    () =>
      this.searchQuery().trim().length > 0 ||
      this.selectedPeriodKey() !== 'all' ||
      this.selectedPerson() !== 'all' ||
      this.selectedStatus() !== 'all' ||
      this.selectedBank() !== 'all',
  );

  protected readonly filteredLoans = computed(() => {
    const query = this.searchQuery().trim().toLowerCase();
    const periodKey = this.selectedPeriodKey();
    const period =
      periodKey === 'all'
        ? null
        : (this.periodOptions().find((p) => p.start === periodKey) ?? null);
    const person = this.selectedPerson();
    const status = this.selectedStatus();
    const bank = this.selectedBank();

    return this.loansStore.loans().filter((loan) => {
      if (period && !isDateInPeriod(loan.date, period)) {
        return false;
      }
      if (person !== 'all' && loan.person !== person) {
        return false;
      }
      if (status === 'open' && loan.paid) {
        return false;
      }
      if (status === 'paid' && !loan.paid) {
        return false;
      }
      if (bank !== 'all' && loan.bank !== bank) {
        return false;
      }
      if (
        query &&
        !loan.description.toLowerCase().includes(query) &&
        !loan.person.toLowerCase().includes(query)
      ) {
        return false;
      }
      return true;
    });
  });

  protected readonly filteredOpenLoans = computed(() =>
    this.filteredLoans().filter((loan) => !loan.paid),
  );

  protected readonly filteredOpenTotalCents = computed(() =>
    this.filteredOpenLoans().reduce((sum, loan) => sum + loan.amountCents, 0),
  );

  protected readonly filteredOpenCount = computed(() => this.filteredOpenLoans().length);

  protected readonly filteredOpenByPerson = computed<readonly PersonLoanTotal[]>(() => {
    const grouped = new Map<string, { totalCents: number; count: number }>();

    for (const loan of this.filteredOpenLoans()) {
      const current = grouped.get(loan.person) ?? { totalCents: 0, count: 0 };
      grouped.set(loan.person, {
        totalCents: current.totalCents + loan.amountCents,
        count: current.count + 1,
      });
    }

    return Array.from(grouped.entries())
      .map(([person, stats]) => ({ person, ...stats }))
      .sort((a, b) => b.totalCents - a.totalCents || a.person.localeCompare(b.person, 'pt-BR'));
  });

  protected categoryName(categoryId: string): string {
    return this.categoriesStore.categoryById().get(categoryId)?.name ?? 'Sem categoria';
  }

  protected onSearchInput(event: Event): void {
    this.searchQuery.set((event.target as HTMLInputElement).value);
  }

  protected resetFilters(): void {
    this.searchQuery.set('');
    this.selectedPeriodKey.set('all');
    this.selectedPerson.set('all');
    this.selectedStatus.set('all');
    this.selectedBank.set('all');
  }

  protected openCreateDialog(): void {
    this.editingLoan.set(null);
    this.dialogOpen.set(true);
  }

  protected openEditDialog(loan: Loan): void {
    this.editingLoan.set(loan);
    this.dialogOpen.set(true);
  }

  protected async handleSaved(event: { id?: string; payload: CreateLoanInput }): Promise<void> {
    try {
      if (event.id) {
        await this.loansStore.update(event.id, event.payload);
        toast.success('Alterações salvas.');
        return;
      }

      await this.loansStore.add(event.payload);
      toast.success('Empréstimo salvo.');
    } catch {
      // Error toast is handled by apiErrorInterceptor.
    }
  }

  protected async togglePaid(loan: Loan): Promise<void> {
    try {
      await this.loansStore.togglePaid(loan.id);
      toast.success(
        loan.paid
          ? `Empréstimo "${loan.description}" marcado como não pago.`
          : `Empréstimo "${loan.description}" marcado como pago.`,
      );
    } catch {
      // Error toast is handled by apiErrorInterceptor.
    }
  }

  protected confirmRemoval(): void {
    const item = this.pendingRemoval();
    this.pendingRemoval.set(null);
    if (item) {
      void this.removeLoan(item);
    }
  }

  private async removeLoan(loan: Loan): Promise<void> {
    try {
      await this.loansStore.remove(loan.id);
      toast.success(`Empréstimo "${loan.description}" excluído.`);
    } catch {
      // Error toast is handled by apiErrorInterceptor.
    }
  }
}
