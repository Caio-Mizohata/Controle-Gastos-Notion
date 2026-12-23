import { Component, computed, effect, inject, input, model, output, signal } from '@angular/core';
import { form, FormField, min, required, submit, validate } from '@angular/forms/signals';
import { HlmButtonImports } from '@spartan-ng/helm/button';
import { HlmDialogImports } from '@spartan-ng/helm/dialog';
import { HlmFieldImports } from '@spartan-ng/helm/field';
import { HlmInputImports } from '@spartan-ng/helm/input';
import { HlmNativeSelectImports } from '@spartan-ng/helm/native-select';
import { HlmToggleGroupImports } from '@spartan-ng/helm/toggle-group';
import { CategoriesStore, SettingsStore } from '../core/data';
import {
  formatCentsAsMaskedInput,
  isValidIsoDate,
  parseMaskedCurrencyToCents,
} from '../core/format';
import {
  Bank,
  BANKS,
  CreateTransactionInput,
  Transaction,
  TransactionType,
} from '../core/models';

interface TransactionFormModel {
  title: string;
  type: TransactionType;
  amountCents: number;
  date: string;
  categoryId: string;
  bank: Bank;
}

@Component({
  selector: 'app-transaction-dialog',
  imports: [
    FormField,
    HlmDialogImports,
    HlmFieldImports,
    HlmInputImports,
    HlmNativeSelectImports,
    HlmToggleGroupImports,
    HlmButtonImports,
  ],
  templateUrl: './transaction-dialog.html',
})
export class TransactionDialog {
  private readonly _categoriesStore = inject(CategoriesStore);
  private readonly _settingsStore = inject(SettingsStore);

  readonly open = model<boolean>(false);
  readonly fixedType = input<TransactionType | null>(null);
  readonly editing = input<Transaction | null>(null);

  readonly saved = output<{ id?: string; payload: CreateTransactionInput }>();

  protected readonly banks = BANKS;
  protected readonly submitted = signal(false);
  protected readonly amountTouched = signal(false);

  protected readonly model = signal<TransactionFormModel>({
    title: '',
    type: 'expense',
    amountCents: 0,
    date: this._settingsStore.referenceDate(),
    categoryId: '',
    bank: 'C6 Bank',
  });

  protected readonly txForm = form(this.model, (s) => {
    required(s.title, { message: 'Informe a descrição da transação.' });
    min(s.amountCents, 1, { message: 'Informe um valor maior que zero.' });
    required(s.date, { message: 'Informe a data.' });
    validate(s.date, ({ value }) =>
      isValidIsoDate(value())
        ? undefined
        : { kind: 'invalidDate', message: 'Informe uma data válida.' },
    );
    required(s.categoryId, { message: 'Selecione uma categoria.' });
    required(s.bank, { message: 'Selecione um banco.' });
  });

  protected readonly availableCategories = computed(() => {
    const type = this.model().type;
    return this._categoriesStore
      .transactionCategories()
      .filter((category) => category.kind === type || category.kind === 'both');
  });

  protected readonly amountDisplay = computed(() => {
    const cents = this.model().amountCents;
    return cents > 0 ? formatCentsAsMaskedInput(cents) : '';
  });

  protected readonly showErrors = computed(() => this.submitted() || this.txForm().touched());

  protected readonly dialogTitle = computed(() => {
    if (this.editing()) {
      return 'Editar movimentação';
    }
    const fixed = this.fixedType();
    if (fixed === 'income') {
      return 'Nova receita';
    }
    if (fixed === 'expense') {
      return 'Nova despesa';
    }
    return 'Nova movimentação';
  });

  protected readonly dialogDescription = computed(() => {
    if (this.editing()) {
      return 'Atualize os dados da movimentação selecionada.';
    }
    return 'Preencha os campos abaixo para registrar o lançamento.';
  });

  protected readonly submitLabel = computed(() =>
    this.editing() ? 'Salvar alterações' : 'Salvar movimentação',
  );

  constructor() {
    effect(() => {
      if (!this.open()) {
        return;
      }

      const editing = this.editing();
      const defaultType = editing?.type ?? this.fixedType() ?? 'expense';
      const matchingCategories = this._categoriesStore
        .transactionCategories()
        .filter((category) => category.kind === defaultType || category.kind === 'both');
      const fallbackCategoryId = matchingCategories[0]?.id ?? '';

      this.submitted.set(false);
      this.amountTouched.set(false);
      this.model.set({
        title: editing?.title ?? '',
        type: defaultType,
        amountCents: editing?.amountCents ?? 0,
        date: editing?.date ?? this._settingsStore.referenceDate(),
        categoryId: editing?.categoryId ?? fallbackCategoryId,
        bank: editing?.bank ?? 'C6 Bank',
      });
      this.txForm().reset();
    });
  }

  protected onDialogStateChange(state: 'open' | 'closed'): void {
    this.open.set(state === 'open');
  }

  protected onTypeChange(value: string | string[] | null | undefined): void {
    const nextType = Array.isArray(value) ? value[0] : value;
    if (nextType !== 'income' && nextType !== 'expense') {
      return;
    }

    const validCategories = this._categoriesStore
      .transactionCategories()
      .filter((category) => category.kind === nextType || category.kind === 'both');

    this.model.update((current) => {
      const stillValid = validCategories.some((c) => c.id === current.categoryId);
      return {
        ...current,
        type: nextType,
        categoryId: stillValid ? current.categoryId : (validCategories[0]?.id ?? ''),
      };
    });
  }

  protected onAmountInput(event: Event): void {
    const inputEl = event.target as HTMLInputElement;
    const cents = parseMaskedCurrencyToCents(inputEl.value);
    this.model.update((current) => ({ ...current, amountCents: cents }));
    inputEl.value = cents > 0 ? formatCentsAsMaskedInput(cents) : '';
  }

  protected onCategoryChange(value: string | null | undefined): void {
    if (!value) {
      return;
    }
    this.model.update((current) => ({ ...current, categoryId: value }));
  }

  protected onBankChange(value: string | null | undefined): void {
    if (!value || !BANKS.includes(value as Bank)) {
      return;
    }
    this.model.update((current) => ({ ...current, bank: value as Bank }));
  }

  protected close(): void {
    this.open.set(false);
  }

  protected onSubmit(event: Event): void {
    event.preventDefault();
    this.submitted.set(true);
    this.amountTouched.set(true);

    submit(this.txForm, async () => {
      const value = this.model();
      this.saved.emit({
        id: this.editing()?.id,
        payload: {
          title: value.title.trim(),
          type: value.type,
          amountCents: value.amountCents,
          date: value.date,
          categoryId: value.categoryId,
          bank: value.bank,
        },
      });
      this.open.set(false);
    });
  }
}
