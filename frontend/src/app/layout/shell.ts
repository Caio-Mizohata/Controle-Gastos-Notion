import { Component } from '@angular/core';
import { RouterOutlet } from '@angular/router';
import { HlmSidebarImports } from '@spartan-ng/helm/sidebar';
import { HlmToasterImports } from '@spartan-ng/helm/sonner';
import { AppHeader } from './header';
import { AppSidebar } from './sidebar';

@Component({
  selector: 'app-shell',
  imports: [RouterOutlet, HlmSidebarImports, HlmToasterImports, AppSidebar, AppHeader],
  templateUrl: './shell.html',
})
export class Shell {}
