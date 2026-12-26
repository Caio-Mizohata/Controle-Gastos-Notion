import { Component, computed, inject, input, linkedSignal, signal } from '@angular/core';
import { HlmButtonImports } from '@spartan-ng/helm/button';
import { HlmSpinnerImports } from '@spartan-ng/helm/spinner';
import { toast } from '@spartan-ng/brain/sonner';
import { NotionOutboxStore } from '../../../core/data';
import { CurrencyCentsPipe, IsoDatePipe } from '../../../core/format';
import {
  NotionChoice,
  NotionEntity,
  NotionNameDifference,
  NotionOutboxComparison,
  NotionOutboxItem,
} from '../../../core/models';

const OPERATION_LABELS: Record<NotionOutboxItem['operation'], string> = {
  create: 'Criação',
  update: 'Edição',
  delete: 'Exclusão',
};

/** Sending app edits to Notion: switch, queue status, conflicts and names. */
@Component({
  selector: 'app-notion-push',
  imports: [HlmButtonImports, HlmSpinnerImports, CurrencyCentsPipe, IsoDatePipe],
  templateUrl: './notion-push.html',
})
export class NotionPush {
  protected readonly store = inject(NotionOutboxStore);
  /** What the switch controls. The queue shows both. */
  readonly entity = input<NotionEntity>('transaction');
  protected readonly available = computed(() => this.store.isAvailable(this.entity()));
  protected readonly enabled = computed(() => this.store.isEnabled(this.entity()));
  protected readonly operationLabels = OPERATION_LABELS;

  protected readonly busy = signal(false);
  protected readonly comparison = signal<NotionOutboxComparison | null>(null);

  /** Null until the user asks for the comparison. */
  protected readonly names = signal<readonly NotionNameDifference[] | null>(null);
  protected readonly selectedNames = linkedSignal<
    readonly NotionNameDifference[] | null,
    ReadonlySet<number>
  >({
    source: this.names,
    computation: () => new Set(),
  });
  protected readonly allNamesSelected = computed(
    () => this.selectedNames().size > 0 && this.selectedNames().size === this.names()?.length,
  );

  protected readonly lastSentAt = computed(() => {
    const value = this.store.summary().lastSentAt;
    return value
      ? new Date(value).toLocaleString('pt-BR', { dateStyle: 'short', timeStyle: 'short' })
      : null;
  });

  protected toggle(): Promise<void> {
    return this._run(() => this.store.setEnabled(!this.enabled(), this.entity()));
  }

  protected retry(): Promise<void> {
    return this._run(() => this.store.retry());
  }

  protected queueIcons(): Promise<void> {
    return this._run(() => this.store.queueIcons());
  }

  protected compare(item: NotionOutboxItem): Promise<void> {
    if (this.comparison()?.jobId === item.jobId) {
      this.comparison.set(null);
      return Promise.resolve();
    }

    return this._run(async () => {
      this.comparison.set(await this.store.compare(item.jobId));
    });
  }

  protected resolve(jobId: number, choice: NotionChoice): Promise<void> {
    return this._run(async () => {
      const message = await this.store.resolve(jobId, choice);
      this.comparison.set(null);
      return message;
    });
  }

  protected compareNames(): Promise<void> {
    return this._run(async () => {
      this.names.set(await this.store.listNameDifferences());
    });
  }

  protected toggleName(transactionId: number): void {
    this.selectedNames.update((current) => {
      const next = new Set(current);
      if (!next.delete(transactionId)) {
        next.add(transactionId);
      }
      return next;
    });
  }

  protected toggleAllNames(): void {
    const all = this.names() ?? [];
    this.selectedNames.set(
      this.allNamesSelected() ? new Set() : new Set(all.map((item) => item.transactionId)),
    );
  }

  protected applyNames(choice: NotionChoice): Promise<void> {
    const selected = (this.names() ?? []).filter((item) =>
      this.selectedNames().has(item.transactionId),
    );
    return this._run(async () => {
      const message = await this.store.applyNames(choice, selected);
      this.names.update(
        (items) => items?.filter((item) => !selected.includes(item)) ?? null,
      );
      return message;
    });
  }

  private async _run(action: () => Promise<string | void>): Promise<void> {
    this.busy.set(true);
    try {
      const message = await action();
      if (message) {
        toast.success(message);
      }
    } catch {
      // Error toast is handled by apiErrorInterceptor.
    } finally {
      this.busy.set(false);
    }
  }
}
