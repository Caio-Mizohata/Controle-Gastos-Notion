import { Component, input, output } from '@angular/core';
import { NgIcon, provideIcons } from '@ng-icons/core';
import { lucideChevronLeft, lucideChevronRight } from '@ng-icons/lucide';
import { HlmButtonImports } from '@spartan-ng/helm/button';

@Component({
  selector: 'app-period-picker',
  imports: [NgIcon, HlmButtonImports],
  providers: [provideIcons({ lucideChevronLeft, lucideChevronRight })],
  templateUrl: './period-picker.html',
})
export class PeriodPicker {
  readonly label = input.required<string>();
  readonly nextDisabled = input<boolean>(false);

  readonly previous = output<void>();
  readonly next = output<void>();
}
