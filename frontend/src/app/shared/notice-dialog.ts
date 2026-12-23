import { Component, input, model } from '@angular/core';
import { NgIcon, provideIcons } from '@ng-icons/core';
import { lucideAlertCircle, lucideCheck } from '@ng-icons/lucide';
import { HlmButtonImports } from '@spartan-ng/helm/button';
import { HlmDialogImports } from '@spartan-ng/helm/dialog';

@Component({
  selector: 'app-notice-dialog',
  imports: [NgIcon, HlmDialogImports, HlmButtonImports],
  providers: [provideIcons({ lucideCheck, lucideAlertCircle })],
  templateUrl: './notice-dialog.html',
})
export class NoticeDialog {
  readonly open = model<boolean>(false);
  readonly title = input.required<string>();
  readonly message = input.required<string>();
  readonly variant = input<'success' | 'error'>('success');

  protected onStateChange(state: 'open' | 'closed'): void {
    this.open.set(state === 'open');
  }

  protected close(): void {
    this.open.set(false);
  }
}
