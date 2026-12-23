import { Component, computed, input } from '@angular/core';
import { HlmCardImports } from '@spartan-ng/helm/card';
import { HlmSkeletonImports } from '@spartan-ng/helm/skeleton';
import { hlm } from '@spartan-ng/helm/utils';

@Component({
  selector: 'app-summary-card',
  imports: [HlmCardImports, HlmSkeletonImports],
  templateUrl: './summary-card.html',
})
export class SummaryCard {
  readonly label = input.required<string>();
  readonly value = input.required<string>();
  readonly subtitle = input<string>('');
  readonly variant = input<'neutral' | 'highlight'>('neutral');
  readonly loading = input<boolean>(false);
  readonly failed = input<boolean>(false);

  protected readonly cardClass = computed(() =>
    hlm(
      'gap-2 rounded-2xl shadow-none',
      this.variant() === 'highlight'
        ? 'bg-primary text-primary-foreground border-primary'
        : 'bg-card text-card-foreground border-border',
    ),
  );

  protected readonly labelClass = computed(() =>
    hlm(
      'text-[13px] font-medium',
      this.variant() === 'highlight' ? 'text-primary-foreground/80' : 'text-muted-foreground',
    ),
  );

  protected readonly subtitleClass = computed(() =>
    hlm(
      'text-xs',
      this.variant() === 'highlight' ? 'text-primary-foreground/75' : 'text-muted-foreground',
    ),
  );
}
