import { Component, inject, signal } from '@angular/core';
import { Router, RouterLink, RouterLinkActive } from '@angular/router';
import { NgIcon, provideIcons } from '@ng-icons/core';
import {
  lucideArrowLeftRight,
  lucideHandshake,
  lucideLayoutDashboard,
  lucideLogOut,
  lucideSettings,
  lucideTag,
  lucideTrendingDown,
  lucideTrendingUp,
  lucideWallet,
} from '@ng-icons/lucide';
import { HlmButtonImports } from '@spartan-ng/helm/button';
import { HlmSidebarImports } from '@spartan-ng/helm/sidebar';
import { AuthStore } from '../core/data';
import { MANAGEMENT_NAV_ITEMS, PRIMARY_NAV_ITEMS } from './navigation';

@Component({
  selector: 'app-sidebar',
  imports: [RouterLink, RouterLinkActive, NgIcon, HlmButtonImports, HlmSidebarImports],
  providers: [
    provideIcons({
      lucideWallet,
      lucideLayoutDashboard,
      lucideLogOut,
      lucideArrowLeftRight,
      lucideTrendingUp,
      lucideTrendingDown,
      lucideHandshake,
      lucideTag,
      lucideSettings,
    }),
  ],
  templateUrl: './sidebar.html',
})
export class AppSidebar {
  private readonly _auth = inject(AuthStore);
  private readonly _router = inject(Router);

  protected readonly user = this._auth.user;
  protected readonly signingOut = signal(false);
  protected readonly primaryItems = PRIMARY_NAV_ITEMS;
  protected readonly managementItems = MANAGEMENT_NAV_ITEMS;

  protected async signOut(): Promise<void> {
    this.signingOut.set(true);
    try {
      await this._auth.logout();
      await this._router.navigateByUrl('/login');
    } catch {
      // Error toast is handled by apiErrorInterceptor; the session is still active.
    } finally {
      this.signingOut.set(false);
    }
  }
}
