import { HttpErrorResponse } from '@angular/common/http';
import { Component, inject, signal } from '@angular/core';
import {
  email,
  form,
  FormField,
  maxLength,
  minLength,
  required,
  submit,
  validate,
} from '@angular/forms/signals';
import { Router, RouterLink } from '@angular/router';
import { HlmButtonImports } from '@spartan-ng/helm/button';
import { HlmFieldImports } from '@spartan-ng/helm/field';
import { HlmInputImports } from '@spartan-ng/helm/input';
import { AuthStore } from '../../core/data';
import { resolveHttpErrorMessage } from '../../core/http';
import { AuthPage } from './auth-page';

@Component({
  selector: 'app-register',
  imports: [FormField, RouterLink, HlmButtonImports, HlmFieldImports, HlmInputImports, AuthPage],
  templateUrl: './register.html',
})
export class Register {
  private readonly _auth = inject(AuthStore);
  private readonly _router = inject(Router);

  protected readonly showErrors = signal(false);
  protected readonly showPassword = signal(false);
  protected readonly errorMessage = signal('');
  protected readonly model = signal({ name: '', email: '', password: '', confirmPassword: '' });
  protected readonly registerForm = form(this.model, (s) => {
    required(s.name, { message: 'Informe seu nome.' });
    maxLength(s.name, 100, { message: 'O nome deve ter no máximo 100 caracteres.' });
    required(s.email, { message: 'Informe seu e-mail.' });
    email(s.email, { message: 'Informe um e-mail válido.' });
    required(s.password, { message: 'Crie uma senha.' });
    minLength(s.password, 8, { message: 'A senha deve ter pelo menos 8 caracteres.' });
    maxLength(s.password, 128, { message: 'A senha deve ter no máximo 128 caracteres.' });
    required(s.confirmPassword, { message: 'Repita a senha.' });
    validate(s.confirmPassword, ({ value, valueOf }) =>
      value() === valueOf(s.password)
        ? undefined
        : { kind: 'mismatch', message: 'As senhas não coincidem.' },
    );
  });

  protected onSubmit(event: Event): void {
    event.preventDefault();
    this.showErrors.set(true);
    this.errorMessage.set('');

    submit(this.registerForm, async () => {
      const { name, email: address, password } = this.model();
      try {
        await this._auth.register({ name: name.trim(), email: address.trim(), password });
      } catch (error: unknown) {
        this.errorMessage.set(
          error instanceof HttpErrorResponse
            ? resolveHttpErrorMessage(error)
            : 'Não foi possível criar a conta. Tente novamente.',
        );
        return;
      }
      await this._router.navigateByUrl('/');
    });
  }
}
