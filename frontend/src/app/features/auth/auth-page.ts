import { Component, input } from '@angular/core';
import { NgIcon, provideIcons } from '@ng-icons/core';
import { lucideWallet } from '@ng-icons/lucide';
import { HlmCardImports } from '@spartan-ng/helm/card';

/** Frame shared by the login and register pages. */
@Component({
  selector: 'app-auth-page',
  imports: [NgIcon, HlmCardImports],
  providers: [provideIcons({ lucideWallet })],
  template: `
    <main class="flex min-h-svh flex-col items-center justify-center gap-6 bg-background px-4 py-10">
      <div class="flex items-center gap-2.5">
        <span
          class="flex size-8 items-center justify-center rounded-md bg-primary text-primary-foreground"
          aria-hidden="true"
        >
          <ng-icon name="lucideWallet" class="text-[length:--spacing(4)]" />
        </span>
        <span class="font-semibold tracking-tight">Controle de Gastos</span>
      </div>

      <section hlmCard class="w-full max-w-sm rounded-2xl shadow-none">
        <div hlmCardHeader>
          <h1 hlmCardTitle class="text-lg font-semibold">{{ title() }}</h1>
          <p hlmCardDescription>{{ description() }}</p>
        </div>
        <div hlmCardContent>
          <ng-content />
        </div>
      </section>
    </main>
  `,
})
export class AuthPage {
  readonly title = input.required<string>();
  readonly description = input.required<string>();
}
