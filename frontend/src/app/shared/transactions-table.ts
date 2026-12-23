import { Component, computed, input, linkedSignal, output } from '@angular/core';
import { NgIcon, provideIcons } from '@ng-icons/core';
import {
  lucideChevronLeft,
  lucideChevronRight,
  lucidePencil,
  lucideReceipt,
  lucideTrash2,
} from '@ng-icons/lucide';
import { HlmBadgeImports } from '@spartan-ng/helm/badge';
import { HlmButtonImports } from '@spartan-ng/helm/button';
import { HlmEmptyImports } from '@spartan-ng/helm/empty';
import { HlmSkeletonImports } from '@spartan-ng/helm/skeleton';
import { HlmTableImports } from '@spartan-ng/helm/table';
import { formatSignedCurrency, IsoDatePipe } from '../core/format';
import { Category, Transaction } from '../core/models';
import { LoadError } from './load-error';

@Component({
  selector: 'app-transactions-table',
  imports: [
    NgIcon,
    HlmTableImports,
    HlmBadgeImports,
    HlmButtonImports,
    HlmEmptyImports,
    HlmSkeletonImports,
    IsoDatePipe,
    LoadError,
  ],
  providers: [
    provideIcons({
      lucidePencil,
      lucideTrash2,
      lucideReceipt,
      lucideChevronLeft,
      lucideChevronRight,
    }),
  ],
  templateUrl: './transactions-table.html',
})
export class TransactionsTable {
  readonly transactions = input.required<readonly Transaction[]>();
  readonly categories = input.required<ReadonlyMap<string, Category>>();
  readonly loading = input<boolean>(false);
  readonly failed = input<boolean>(false);
  readonly showTypeColumn = input<boolean>(true);
  readonly showActions = input<boolean>(true);
  readonly pageSize = input<number>(8);
  readonly emptyTitle = input<string>('Nenhuma movimentação encontrada');
  readonly emptyDescription = input<string>('Ajuste os filtros ou registre uma nova movimentação.');

  readonly edit = output<Transaction>();
  readonly remove = output<Transaction>();
  readonly retry = output<void>();

  protected readonly totalPages = computed(() => {
    const size = this.pageSize();
    if (size <= 0) {
      return 1;
    }
    return Math.max(1, Math.ceil(this.transactions().length / size));
  });

  protected readonly currentPage = linkedSignal<number, number>({
    source: () => this.totalPages(),
    computation: (pages, previous) => {
      const prev = previous?.value ?? 1;
      return Math.min(Math.max(prev, 1), pages);
    },
  });

  protected readonly showPagination = computed(
    () => this.pageSize() > 0 && this.transactions().length > this.pageSize(),
  );

  protected readonly pagedTransactions = computed(() => {
    const size = this.pageSize();
    const list = this.transactions();
    if (size <= 0) {
      return list;
    }
    const start = (this.currentPage() - 1) * size;
    return list.slice(start, start + size);
  });

  protected readonly rangeStart = computed(() => {
    const size = this.pageSize();
    return (this.currentPage() - 1) * size + 1;
  });

  protected readonly rangeEnd = computed(() => {
    const size = this.pageSize();
    return Math.min(this.currentPage() * size, this.transactions().length);
  });

  protected categoryName(categoryId: string): string {
    return this.categories().get(categoryId)?.name ?? 'Sem categoria';
  }

  protected formatSigned(tx: Transaction): string {
    return formatSignedCurrency(tx.amountCents, tx.type);
  }

  protected previousPage(): void {
    this.currentPage.update((page) => Math.max(1, page - 1));
  }

  protected nextPage(): void {
    this.currentPage.update((page) => Math.min(this.totalPages(), page + 1));
  }
}
