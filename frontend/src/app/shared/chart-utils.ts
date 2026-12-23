import { afterNextRender, DestroyRef, ElementRef, inject, signal, Signal } from '@angular/core';
import { formatCurrency } from '../core/format';

const GRID_STEPS = 4;

/** Rounds up so that each of the four grid steps is a readable value. */
export function niceAxisMax(maxCents: number): number {
  const rawStep = maxCents / GRID_STEPS;
  const magnitude = 10 ** Math.floor(Math.log10(rawStep));
  const factor = [1, 2, 2.5, 5, 10].find((f) => f * magnitude >= rawStep) ?? 10;
  return factor * magnitude * GRID_STEPS;
}

export function formatCompactBrl(cents: number): string {
  const reais = cents / 100;
  if (reais >= 1000) {
    const k = reais / 1000;
    const formatted = Number.isInteger(k) ? String(k) : k.toFixed(1).replace('.', ',');
    return `R$ ${formatted}k`;
  }
  return `R$ ${Math.round(reais)}`;
}

/** Currency with an explicit sign for positive values too. */
export function formatSignedCurrency(cents: number): string {
  return cents > 0 ? `+${formatCurrency(cents)}` : formatCurrency(cents);
}

/** Width of the element in pixels, so that SVG text is not scaled. Needs an injection context. */
export function observeWidth(element: Signal<ElementRef<HTMLElement>>): Signal<number> {
  const width = signal(600);
  const destroyRef = inject(DestroyRef);

  afterNextRender(() => {
    if (typeof ResizeObserver === 'undefined') {
      return;
    }

    const observer = new ResizeObserver(([entry]) => {
      const next = Math.round(entry.contentRect.width);
      if (next > 0) {
        width.set(next);
      }
    });
    observer.observe(element().nativeElement);
    destroyRef.onDestroy(() => observer.disconnect());
  });

  return width.asReadonly();
}
