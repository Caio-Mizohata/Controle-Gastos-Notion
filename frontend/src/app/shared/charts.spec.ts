import { Type } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { CalendarHeatmap } from './calendar-heatmap';
import { LineChart } from './line-chart';
import { RankingChart } from './ranking-chart';
import { SummaryCard } from './summary-card';

function render<T>(type: Type<T>, inputs: Record<string, unknown>): HTMLElement {
  const fixture = TestBed.createComponent(type);
  for (const [name, value] of Object.entries(inputs)) {
    fixture.componentRef.setInput(name, value);
  }
  fixture.detectChanges();
  return fixture.nativeElement as HTMLElement;
}

describe('charts', () => {
  it('renders empty, single, and zeroed data without invalid numbers', () => {
    const rank = {
      id: 'a',
      label: 'A',
      totalCents: 0,
      percentage: 0,
      changeCents: 0,
      isNew: false,
    };
    const elements = [
      ...[[], [0], [500]].map((primary) => render(LineChart, { primary, primaryLabel: 'Dez' })),
      ...[[], [rank], [{ ...rank, totalCents: 10 }]].map((data) => render(RankingChart, { data })),
      ...[[], [0], [10]].map((values) =>
        render(CalendarHeatmap, {
          data: values.map((totalCents) => ({ date: '2026-12-01', totalCents })),
        }),
      ),
    ];

    for (const element of elements) {
      expect(element.innerHTML).not.toMatch(/NaN|Infinity|undefined/);
    }
  });

  it('expands the ranking beyond eight categories', () => {
    const data = Array.from({ length: 10 }, (_, index) => ({
      id: String(index),
      label: `C${index}`,
      totalCents: 100 - index,
      percentage: 10,
      changeCents: 0,
      isNew: false,
    }));
    const fixture = TestBed.createComponent(RankingChart);
    fixture.componentRef.setInput('data', data);
    fixture.detectChanges();
    const el = fixture.nativeElement as HTMLElement;
    expect(el.querySelectorAll('li')).toHaveLength(8);

    el.querySelector('button')!.click();
    fixture.detectChanges();
    expect(el.querySelectorAll('li')).toHaveLength(10);
  });

  it('shows a hover mini card for the hovered day in LineChart and hides it on mouseleave', () => {
    const fixture = TestBed.createComponent(LineChart);
    fixture.componentRef.setInput('primary', [10_000, 25_000]);
    fixture.componentRef.setInput('secondary', [5_000, 15_000]);
    fixture.componentRef.setInput('primaryLabel', 'Dez');
    fixture.componentRef.setInput('secondaryLabel', 'Nov');
    fixture.detectChanges();

    const el = fixture.nativeElement as HTMLElement;
    expect(el.querySelector('.bg-popover')).toBeNull();

    const rects = el.querySelectorAll('rect');
    rects[1].dispatchEvent(new MouseEvent('mouseenter'));
    fixture.detectChanges();

    const card = el.querySelector('.bg-popover');
    expect(card?.textContent).toContain('Dia 2');
    expect(card?.textContent).toContain('250,00');
    expect(card?.textContent).toContain('150,00');

    el.querySelector('.relative')?.dispatchEvent(new MouseEvent('mouseleave'));
    fixture.detectChanges();
    expect(el.querySelector('.bg-popover')).toBeNull();
  });

  it('draws the sparkline only when there is a trend', () => {
    const base = { label: 'Receitas', value: 'R$ 1' };
    expect(render(SummaryCard, base).querySelector('svg')).toBeNull();
    expect(render(SummaryCard, { ...base, trend: [5] }).querySelector('svg')).toBeNull();
    expect(render(SummaryCard, { ...base, trend: [0, 0] }).innerHTML).not.toContain('NaN');
    expect(render(SummaryCard, { ...base, trend: [1, 3] }).querySelector('svg')).not.toBeNull();
  });
});
