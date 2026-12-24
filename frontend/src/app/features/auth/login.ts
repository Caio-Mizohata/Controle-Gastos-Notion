import { HttpErrorResponse } from '@angular/common/http';
import { Component, inject, input, signal } from '@angular/core';
import { form, FormField, required, submit } from '@angular/forms/signals';
import { Router, RouterLink } from '@angular/router';
import { HlmButtonImports } from '@spartan-ng/helm/button';
import { HlmFieldImports } from '@spartan-ng/helm/field';
import { HlmInputImports } from '@spartan-ng/helm/input';
import { AuthStore } from '../../core/data';
import { resolveHttpErrorMessage } from '../../core/http';
import { AuthPage } from './auth-page';

@Component({
  selector: 'app-login',
  imports: [FormField, RouterLink, HlmButtonImports, HlmFieldImports, HlmInputImports, AuthPage],
  templateUrl: './login.html',
})
export class Login {
  private readonly _auth = inject(AuthStore);
  private readonly _router = inject(Router);

  /** Query param: page the user wanted before being sent here. */
  readonly returnUrl = input<string>();

  protected readonly showErrors = signal(false);
  protected readonly showPassword = signal(false);
  protected readonly errorMessage = signal('');
  protected readonly registrationOpen = signal(false);
  protected readonly model = signal({ email: '', password: '' });
  protected readonly loginForm = form(this.model, (s) => {
    required(s.email, { message: 'Informe seu e-mail.' });
    required(s.password, { message: 'Informe sua senha.' });
  });

  constructor() {
    void this._auth.isRegistrationOpen().then((open) => this.registrationOpen.set(open));
  }

  protected onSubmit(event: Event): void {
    event.preventDefault();
    this.showErrors.set(true);
    this.errorMessage.set('');

    submit(this.loginForm, async () => {
      const { email, password } = this.model();
      try {
        await this._auth.login({ email: email.trim(), password });
      } catch (error: unknown) {
        this.errorMessage.set(
          error instanceof HttpErrorResponse
            ? resolveHttpErrorMessage(error)
            : 'Não foi possível entrar. Tente novamente.',
        );
        return;
      }
      // The router only opens pages of this app, so returnUrl cannot lead to another site.
      await this._router.navigateByUrl(this.returnUrl() || '/');
    });
  }
}
