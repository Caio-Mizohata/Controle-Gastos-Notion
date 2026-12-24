import { httpResource } from '@angular/common/http';
import { computed, inject, Service } from '@angular/core';
import { firstValueFrom } from 'rxjs';
import { Session } from '../auth/session';
import { API_BASE_URL, ApiClient } from '../http';
import { Category, CreateCategoryInput } from '../models';

@Service()
export class CategoriesStore {
  private readonly _baseUrl = inject(API_BASE_URL);
  private readonly _session = inject(Session);
  private readonly _api = inject(ApiClient);

  private readonly _resource = httpResource<Category[]>(() =>
    this._session.authenticated() ? `${this._baseUrl}/categories` : undefined,
  );

  readonly categories = computed<readonly Category[]>(() =>
    this._resource.hasValue() ? this._resource.value() : [],
  );
  readonly loading = computed(() => this._resource.isLoading());
  readonly error = computed(() => this._resource.error());

  readonly transactionCategories = computed(() =>
    this.categories().filter((category) => category.scope === 'transaction'),
  );

  readonly loanCategories = computed(() =>
    this.categories().filter((category) => category.scope === 'loan'),
  );

  readonly categoryById = computed(() => {
    const map = new Map<string, Category>();
    for (const category of this.categories()) {
      map.set(category.id, category);
    }
    return map as ReadonlyMap<string, Category>;
  });

  reload(): void {
    this._resource.reload();
  }

  async add(input: CreateCategoryInput): Promise<Category> {
    const created = await firstValueFrom(
      this._api.createCategory({
        name: input.name.trim(),
        scope: input.scope,
        kind: input.kind,
      }),
    );
    const current = this.categories();
    this._resource.set([...current, created]);
    return created;
  }

  async update(id: string, input: CreateCategoryInput): Promise<Category> {
    const updated = await firstValueFrom(
      this._api.updateCategory(id, {
        name: input.name.trim(),
        scope: input.scope,
        kind: input.kind,
      }),
    );
    const current = this.categories();
    this._resource.set(
      current.map((item) =>
        item.id === id && item.scope === input.scope ? updated : item,
      ),
    );
    return updated;
  }

  async remove(id: string, scope?: Category['scope']): Promise<void> {
    await firstValueFrom(this._api.deleteCategory(id, scope));
    const current = this.categories();
    this._resource.set(
      current.filter((item) => !(item.id === id && (!scope || item.scope === scope))),
    );
  }
}
