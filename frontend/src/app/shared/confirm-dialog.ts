import { Component, input, output } from '@angular/core';
import { HlmButtonImports } from '@spartan-ng/helm/button';
import { HlmDialogImports } from '@spartan-ng/helm/dialog';

@Component({
  selector: 'app-confirm-dialog',
  imports: [HlmDialogImports, HlmButtonImports],
  templateUrl: './confirm-dialog.html',
})
export class ConfirmDialog {
  readonly open = input.required<boolean>();
  readonly title = input.required<string>();
  readonly message = input.required<string>();
  readonly confirmLabel = input<string>('Excluir');

  readonly confirmed = output<void>();
  readonly cancelled = output<void>();

  protected onStateChange(state: 'open' | 'closed'): void {
    if (state === 'closed' && this.open()) {
      this.cancelled.emit();
    }
  }
}
