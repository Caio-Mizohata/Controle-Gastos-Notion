import { Type } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { BarChart } from './bar-chart';
import { CalendarHeatmap } from './calendar-heatmap';
import { DonutChart } from './donut-chart';

function setup<T>(type: Type<T>, data: unknown) {
  const fixture = TestBed.createComponent(type);
  fixture.componentRef.setInput('data', data);
  fixture.detectChanges();
  const el = fixture.nativeElement as HTMLElement;
  return {
    el,
    fire: (selector: string, event: MouseEvent) => {
      el.querySelector(selector)!.dispatchEvent(event);
      fixture.detectChanges();
    },
    card: () => el.querySelector('app-chart-tooltip')?.textContent ?? null,
  };
}

describe('chart mini card', () => {
  it('shows both series of the hovered month in the bar chart', () => {
    const chart = setup(BarChart, [{ label: 'Dez', primaryCents: 500, secondaryCents: 200 }]);
    expect(chart.card()).toBeNull();

    chart.fire('g', new MouseEvent('mouseenter'));
    expect(chart.card()).toMatch(/Dez.*Receitas.*5,00.*Despesas.*2,00/s);

    chart.fire('.relative', new MouseEvent('mouseleave'));
    expect(chart.card()).toBeNull();
  });

  it('finds the hovered slice of the donut by angle', () => {
    const chart = setup(DonutChart, [
      { id: 'a', label: 'Moradia', valueCents: 7500, percentage: 75 },
      { id: 'b', label: 'Lazer', valueCents: 2500, percentage: 25 },
    ]);
    chart.el.querySelector('svg')!.getBoundingClientRect = () => new DOMRect(0, 0, 180, 180);
    const move = (clientX: number, clientY: number) =>
      chart.fire('svg', new MouseEvent('mousemove', { clientX, clientY }));

    move(156, 90);
    expect(chart.card()).toMatch(/Moradia.*75,00.*75,0%/s);
    move(43, 43);
    expect(chart.card()).toMatch(/Lazer.*25,00.*25,0%/s);
    move(90, 90);
    expect(chart.card()).toBeNull();
  });

  it('shows the weekday and total of the hovered calendar day', () => {
    const chart = setup(CalendarHeatmap, [{ date: '2026-12-01', totalCents: 700 }]);
    chart.fire('button', new MouseEvent('mouseenter'));
    expect(chart.card()).toMatch(/Ter, 01\/12\/2026.*7,00/s);

    chart.fire('.relative', new MouseEvent('mouseleave'));
    expect(chart.card()).toBeNull();
  });
});
