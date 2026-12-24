import { HttpErrorResponse } from '@angular/common/http';
import { inject, Service, signal } from '@angular/core';
import { firstValueFrom } from 'rxjs';
import { Session } from '../auth/session';
import { ApiClient } from '../http';
import { LoginInput, RegisterInput } from '../models';

@Service()
export class AuthStore {
  private readonly _api = inject(ApiClient);
  private readonly _session = inject(Session);
  private readonly _unavailable = signal(false);
  private _bootstrapped = false;
  private _pending: Promise<boolean> | null = null;

  readonly user = this._session.user;
  readonly authenticated = this._session.authenticated;

  /** The API could not tell whether there is a session. */
  readonly unavailable = this._unavailable.asReadonly();

  /** Page to open once the API answers again. */
  requestedUrl = '/';

  /** Asks the API, once, who is signed in. Returns false when it did not answer. */
  bootstrap(requestedUrl: string): Promise<boolean> {
    this.requestedUrl = requestedUrl;
    this._bootstrapped ||= this.authenticated();
    if (this._bootstrapped) {
      return Promise.resolve(true);
    }
    this._pending ??= this._loadUser().finally(() => (this._pending = null));
    return this._pending;
  }

  async login(input: LoginInput): Promise<void> {
    const { user } = await firstValueFrom(this._api.login(input));
    this._session.start(user);
  }

  async register(input: RegisterInput): Promise<void> {
    const { user } = await firstValueFrom(this._api.register(input));
    this._session.start(user);
  }

  async logout(): Promise<void> {
    await firstValueFrom(this._api.logout(), { defaultValue: undefined });
    this._endSession();
  }

  async logoutAll(): Promise<void> {
    await firstValueFrom(this._api.logoutAll(), { defaultValue: undefined });
    this._endSession();
  }

  async changeEmail(currentPassword: string, newEmail: string): Promise<void> {
    const { user } = await firstValueFrom(this._api.changeEmail({ currentPassword, newEmail }));
    this._session.update({ email: user.email });
  }

  async isRegistrationOpen(): Promise<boolean> {
    try {
      return (await firstValueFrom(this._api.getHealth())).registrationOpen;
    } catch {
      return false;
    }
  }

  /** The interceptor may already have ended it, if the server answered 401. */
  private _endSession(): void {
    if (this.authenticated()) {
      this._session.end();
    }
  }

  private async _loadUser(): Promise<boolean> {
    try {
      this._session.start(await firstValueFrom(this._api.getCurrentUser()));
    } catch (error: unknown) {
      if (!(error instanceof HttpErrorResponse && error.status === 401)) {
        this._unavailable.set(true);
        return false;
      }
    }
    this._unavailable.set(false);
    this._bootstrapped = true;
    return true;
  }
}
