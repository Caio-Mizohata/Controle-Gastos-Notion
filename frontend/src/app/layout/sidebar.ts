import { Component } from '@angular/core';
import { RouterLink, RouterLinkActive } from '@angular/router';
import { NgIcon, provideIcons } from '@ng-icons/core';
import {
  lucideArrowLeftRight,
  lucideHandshake,
  lucideLayoutDashboard,
  lucideSettings,
  lucideTag,
  lucideTrendingDown,
  lucideTrendingUp,
  lucideWallet,
} from '@ng-icons/lucide';
import { HlmSidebarImports } from '@spartan-ng/helm/sidebar';
import { MANAGEMENT_NAV_ITEMS, PRIMARY_NAV_ITEMS } from './navigation';

@Component({
  selector: 'app-sidebar',
  imports: [RouterLink, RouterLinkActive, NgIcon, HlmSidebarImports],
  providers: [
    provideIcons({
      lucideWallet,
      lucideLayoutDashboard,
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
  protected readonly primaryItems = PRIMARY_NAV_ITEMS;
  protected readonly managementItems = MANAGEMENT_NAV_ITEMS;
}
