import { Component, inject, signal } from '@angular/core';
import { Router, RouterOutlet } from '@angular/router';
import { HlmButtonImports } from '@spartan-ng/helm/button';
import { HlmToasterImports } from '@spartan-ng/helm/sonner';
import { AuthStore } from './core/data';

@Component({
  imports: [RouterOutlet, HlmButtonImports, HlmToasterImports],
  selector: 'app-root',
  styleUrl: './app.css',
  templateUrl: './app.html',
})
export class App {
  protected readonly auth = inject(AuthStore);
  private readonly _router = inject(Router);
  protected readonly retrying = signal(false);

  protected async retry(): Promise<void> {
    this.retrying.set(true);
    try {
      // The guard asks the API again before opening the page.
      await this._router.navigateByUrl(this.auth.requestedUrl, { onSameUrlNavigation: 'reload' });
    } finally {
      this.retrying.set(false);
    }
  }
}
