import { Component, computed, effect, inject, input, model, output, signal } from '@angular/core';
import { form, FormField, min, required, submit, validate } from '@angular/forms/signals';
import { HlmButtonImports } from '@spartan-ng/helm/button';
import { HlmDialogImports } from '@spartan-ng/helm/dialog';
import { HlmFieldImports } from '@spartan-ng/helm/field';
import { HlmInputImports } from '@spartan-ng/helm/input';
import { HlmNativeSelectImports } from '@spartan-ng/helm/native-select';
import { HlmToggleGroupImports } from '@spartan-ng/helm/toggle-group';
import { CategoriesStore, LoansStore, SettingsStore } from '../../../core/data';
import {
  formatCentsAsMaskedInput,
  isValidIsoDate,
  parseMaskedCurrencyToCents,
} from '../../../core/format';
import {
  Bank,
  BANKS,
  CreateLoanInput,
  Loan,
  PAYMENT_METHOD_LABELS,
  PAYMENT_METHODS,
  PaymentMethod,
} from '../../../core/models';

interface LoanFormModel {
  description: string;
  person: string;
  amountCents: number;
  date: string;
  categoryId: string;
  paymentMethod: PaymentMethod;
  bank: Bank;
  paid: boolean;
}

@Component({
  selector: 'app-loan-dialog',
  imports: [
    FormField,
    HlmDialogImports,
    HlmFieldImports,
    HlmInputImports,
    HlmNativeSelectImports,
    HlmToggleGroupImports,
    HlmButtonImports,
  ],
  templateUrl: './loan-dialog.html',
})
export class LoanDialog {
  protected readonly categoriesStore = inject(CategoriesStore);
  protected readonly loansStore = inject(LoansStore);
  private readonly _settingsStore = inject(SettingsStore);

  readonly open = model<boolean>(false);
  readonly editing = input<Loan | null>(null);
  readonly saved = output<{ id?: string; payload: CreateLoanInput }>();

  protected readonly banks = BANKS;
  protected readonly paymentMethods = PAYMENT_METHODS;
  protected readonly paymentMethodLabels = PAYMENT_METHOD_LABELS;

  protected readonly submitted = signal(false);
  protected readonly amountTouched = signal(false);

  protected readonly model = signal<LoanFormModel>({
    description: '',
    person: '',
    amountCents: 0,
    date: this._settingsStore.referenceDate(),
    categoryId: '',
    paymentMethod: 'pix',
    bank: 'C6 Bank',
    paid: false,
  });

  protected readonly loanForm = form(this.model, (s) => {
    required(s.description, { message: 'Informe a descrição do empréstimo.' });
    required(s.person, { message: 'Informe o nome da pessoa.' });
    min(s.amountCents, 1, { message: 'Informe um valor maior que zero.' });
    required(s.date, { message: 'Informe a data.' });
    validate(s.date, ({ value }) =>
      isValidIsoDate(value())
        ? undefined
        : { kind: 'invalidDate', message: 'Informe uma data válida.' },
    );
    required(s.categoryId, { message: 'Selecione uma categoria.' });
  });

  protected readonly personOptions = computed(() => {
    const list = [...this.loansStore.people()];
    const current = this.editing()?.person.trim();
    if (current && !list.includes(current)) {
      list.push(current);
      list.sort((a, b) => a.localeCompare(b, 'pt-BR'));
    }
    return list;
  });

  protected readonly categoryOptions = computed(() => {
    const merged = new Map<string, { id: string; name: string }>();
    for (const cat of this.categoriesStore.loanCategories()) {
      merged.set(cat.id, { id: cat.id, name: cat.name });
    }
    for (const cat of this.categoriesStore.transactionCategories()) {
      if (!merged.has(cat.id)) {
        merged.set(cat.id, { id: cat.id, name: cat.name });
      }
    }
    return Array.from(merged.values()).sort((a, b) => a.name.localeCompare(b.name, 'pt-BR'));
  });

  protected readonly amountDisplay = computed(() => {
    const cents = this.model().amountCents;
    return cents > 0 ? formatCentsAsMaskedInput(cents) : '';
  });

  protected readonly showErrors = computed(() => this.submitted() || this.loanForm().touched());

  constructor() {
    effect(() => {
      if (!this.open()) {
        return;
      }

      const editing = this.editing();
      const fallbackCategoryId = this.categoryOptions()[0]?.id ?? '';

      this.submitted.set(false);
      this.amountTouched.set(false);
      this.model.set({
        description: editing?.description ?? '',
        person: editing?.person ?? '',
        amountCents: editing?.amountCents ?? 0,
        date: editing?.date ?? this._settingsStore.referenceDate(),
        categoryId: editing?.categoryId ?? fallbackCategoryId,
        paymentMethod: editing?.paymentMethod ?? 'pix',
        bank: editing?.bank ?? 'C6 Bank',
        paid: editing?.paid ?? false,
      });
      this.loanForm().reset();
    });
  }

  protected onDialogStateChange(state: 'open' | 'closed'): void {
    this.open.set(state === 'open');
  }

  protected onAmountInput(event: Event): void {
    const inputEl = event.target as HTMLInputElement;
    const cents = parseMaskedCurrencyToCents(inputEl.value);
    this.model.update((current) => ({ ...current, amountCents: cents }));
    inputEl.value = cents > 0 ? formatCentsAsMaskedInput(cents) : '';
  }

  protected onPersonChange(value: string | null | undefined): void {
    this.model.update((current) => ({ ...current, person: value ?? '' }));
  }

  protected onCategoryChange(value: string | null | undefined): void {
    this.model.update((current) => ({ ...current, categoryId: value ?? '' }));
  }

  protected onPaymentMethodChange(value: string | null | undefined): void {
    if (value && PAYMENT_METHODS.includes(value as PaymentMethod)) {
      this.model.update((current) => ({ ...current, paymentMethod: value as PaymentMethod }));
    }
  }

  protected onBankChange(value: string | null | undefined): void {
    if (value && BANKS.includes(value as Bank)) {
      this.model.update((current) => ({ ...current, bank: value as Bank }));
    }
  }

  protected onStatusChange(value: string | string[] | null | undefined): void {
    const next = Array.isArray(value) ? value[0] : value;
    if (next === 'paid' || next === 'open') {
      this.model.update((current) => ({ ...current, paid: next === 'paid' }));
    }
  }

  protected close(): void {
    this.open.set(false);
  }

  protected onSubmit(event: Event): void {
    event.preventDefault();
    this.submitted.set(true);
    this.amountTouched.set(true);

    submit(this.loanForm, async () => {
      const value = this.model();
      this.saved.emit({
        id: this.editing()?.id,
        payload: {
          description: value.description.trim(),
          person: value.person.trim(),
          amountCents: value.amountCents,
          date: value.date,
          categoryId: value.categoryId,
          paymentMethod: value.paymentMethod,
          bank: value.bank,
          paid: value.paid,
        },
      });
      this.open.set(false);
    });
  }
}
