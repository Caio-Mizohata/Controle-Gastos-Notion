import { httpResource } from '@angular/common/http';
import { computed, inject, Service } from '@angular/core';
import { firstValueFrom } from 'rxjs';
import { Session } from '../auth/session';
import { API_BASE_URL, ApiClient } from '../http';
import { CreateLoanInput, Loan } from '../models';
import { CategoriesStore } from './categories-store';

export interface PersonLoanTotal {
  readonly person: string;
  readonly totalCents: number;
  readonly count: number;
}

@Service()
export class LoansStore {
  private readonly _baseUrl = inject(API_BASE_URL);
  private readonly _session = inject(Session);
  private readonly _api = inject(ApiClient);
  private readonly _categoriesStore = inject(CategoriesStore);

  private readonly _resource = httpResource<Loan[]>(() =>
    this._session.authenticated() ? `${this._baseUrl}/loans` : undefined,
  );

  readonly loading = computed(() => this._resource.isLoading());
  readonly error = computed(() => this._resource.error());

  readonly loans = computed<readonly Loan[]>(() => {
    const items = this._resource.hasValue() ? this._resource.value() : [];
    return [...items].sort((a, b) => b.date.localeCompare(a.date));
  });

  readonly openLoans = computed(() => this.loans().filter((loan) => !loan.paid));

  readonly totalOpenCents = computed(() =>
    this.openLoans().reduce((sum, loan) => sum + loan.amountCents, 0),
  );

  readonly openTotalsByPerson = computed<readonly PersonLoanTotal[]>(() => {
    const grouped = new Map<string, { totalCents: number; count: number }>();

    for (const loan of this.openLoans()) {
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

  readonly people = computed(() => {
    const unique = new Set(
      this.loans()
        .map((loan) => loan.person.trim())
        .filter((name) => name.length > 0),
    );
    return Array.from(unique).sort((a, b) => a.localeCompare(b, 'pt-BR'));
  });

  reload(): void {
    this._resource.reload();
  }

  async add(input: CreateLoanInput): Promise<Loan> {
    const created = await firstValueFrom(
      this._api.createLoan({
        ...input,
        description: input.description.trim(),
        person: input.person.trim(),
        amountCents: Math.abs(Math.round(input.amountCents)),
      }),
    );
    const current = this._resource.hasValue() ? this._resource.value() : [];
    this._resource.set([created, ...current]);
    return created;
  }

  async update(id: string, input: CreateLoanInput): Promise<Loan> {
    const updated = await firstValueFrom(
      this._api.updateLoan(id, {
        ...input,
        description: input.description.trim(),
        person: input.person.trim(),
        amountCents: Math.abs(Math.round(input.amountCents)),
      }),
    );
    const current = this._resource.hasValue() ? this._resource.value() : [];
    this._resource.set(current.map((item) => (item.id === id ? updated : item)));
    if (current.find((item) => item.id === id)?.categoryId !== updated.categoryId) {
      this._categoriesStore.reload();
    }
    return updated;
  }

  async togglePaid(id: string): Promise<Loan | null> {
    const existing = this.loans().find((loan) => loan.id === id);
    if (!existing) {
      return null;
    }
    const { id: _id, ...rest } = existing;
    return this.update(id, { ...rest, paid: !existing.paid });
  }

  async remove(id: string): Promise<void> {
    await firstValueFrom(this._api.deleteLoan(id));
    const current = this._resource.hasValue() ? this._resource.value() : [];
    this._resource.set(current.filter((item) => item.id !== id));
    // A category that is not saved only exists while some entry uses it.
    this._categoriesStore.reload();
  }
}
