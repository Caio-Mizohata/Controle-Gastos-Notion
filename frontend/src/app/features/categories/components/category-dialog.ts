import { Component, computed, effect, input, model, output, signal } from '@angular/core';
import { form, FormField, required, submit } from '@angular/forms/signals';
import { HlmButtonImports } from '@spartan-ng/helm/button';
import { HlmDialogImports } from '@spartan-ng/helm/dialog';
import { HlmFieldImports } from '@spartan-ng/helm/field';
import { HlmInputImports } from '@spartan-ng/helm/input';
import { HlmToggleGroupImports } from '@spartan-ng/helm/toggle-group';
import { Category, CategoryKind, CategoryScope, CreateCategoryInput } from '../../../core/models';

interface CategoryFormModel {
  name: string;
  scope: CategoryScope;
  kind: CategoryKind;
}

@Component({
  selector: 'app-category-dialog',
  imports: [
    FormField,
    HlmDialogImports,
    HlmFieldImports,
    HlmInputImports,
    HlmToggleGroupImports,
    HlmButtonImports,
  ],
  templateUrl: './category-dialog.html',
})
export class CategoryDialog {
  readonly open = model<boolean>(false);
  readonly editing = input<Category | null>(null);
  readonly saved = output<{ id?: string; payload: CreateCategoryInput }>();

  protected readonly submitted = signal(false);

  protected readonly model = signal<CategoryFormModel>({
    name: '',
    scope: 'transaction',
    kind: 'expense',
  });

  protected readonly categoryForm = form(this.model, (s) => {
    required(s.name, { message: 'Informe o nome da categoria.' });
  });

  protected readonly showErrors = computed(() => this.submitted() || this.categoryForm().touched());

  constructor() {
    effect(() => {
      if (!this.open()) {
        return;
      }

      const editing = this.editing();
      this.submitted.set(false);
      this.model.set({
        name: editing?.name ?? '',
        scope: editing?.scope ?? 'transaction',
        kind: editing?.kind ?? 'expense',
      });
      this.categoryForm().reset();
    });
  }

  protected onDialogStateChange(state: 'open' | 'closed'): void {
    this.open.set(state === 'open');
  }

  protected onScopeChange(value: string | string[] | null | undefined): void {
    const next = Array.isArray(value) ? value[0] : value;
    if (next !== 'transaction' && next !== 'loan') {
      return;
    }
    this.model.update((current) => ({
      ...current,
      scope: next,
      kind: next === 'loan' ? 'expense' : current.kind,
    }));
  }

  protected onKindChange(value: string | string[] | null | undefined): void {
    const next = Array.isArray(value) ? value[0] : value;
    if (next === 'income' || next === 'expense' || next === 'both') {
      this.model.update((current) => ({ ...current, kind: next }));
    }
  }

  protected close(): void {
    this.open.set(false);
  }

  protected onSubmit(event: Event): void {
    event.preventDefault();
    this.submitted.set(true);

    submit(this.categoryForm, async () => {
      const value = this.model();
      this.saved.emit({
        id: this.editing()?.id,
        payload: {
          name: value.name.trim(),
          scope: value.scope,
          kind: value.scope === 'loan' ? 'expense' : value.kind,
        },
      });
      this.open.set(false);
    });
  }
}
