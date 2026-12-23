import { Component, input, output } from '@angular/core';
import { HlmButtonImports } from '@spartan-ng/helm/button';
import { HlmEmptyImports } from '@spartan-ng/helm/empty';

@Component({
  selector: 'app-load-error',
  imports: [HlmButtonImports, HlmEmptyImports],
  templateUrl: './load-error.html',
})
export class LoadError {
  readonly title = input<string>('Não foi possível carregar os dados');

  readonly retry = output<void>();
}
