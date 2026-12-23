export type CategoryScope = 'transaction' | 'loan';

export type CategoryKind = 'income' | 'expense' | 'both';

export interface Category {
  readonly id: string;
  readonly name: string;
  readonly scope: CategoryScope;
  readonly kind: CategoryKind;
}

export interface CreateCategoryInput {
  readonly name: string;
  readonly scope: CategoryScope;
  readonly kind: CategoryKind;
}
