import { Component } from '@angular/core';
import { RouterLink, RouterLinkActive } from '@angular/router';
import { NgIcon, provideIcons } from '@ng-icons/core';
import { lucideUser } from '@ng-icons/lucide';
import { HlmButtonImports } from '@spartan-ng/helm/button';
import { HlmSidebarImports } from '@spartan-ng/helm/sidebar';

@Component({
  selector: 'app-header',
  imports: [RouterLink, RouterLinkActive, NgIcon, HlmButtonImports, HlmSidebarImports],
  providers: [provideIcons({ lucideUser })],
  templateUrl: './header.html',
})
export class AppHeader {}
