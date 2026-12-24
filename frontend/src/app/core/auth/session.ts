import { computed, Service, signal } from '@angular/core';
import { Subject } from 'rxjs';
import { AuthUser } from '../models';

/**
 * Who is signed in. The token itself is an HttpOnly cookie that this code never sees.
 * Kept free of dependencies so that interceptors and stores can both use it.
 */
@Service()
export class Session {
  private readonly _user = signal<AuthUser | null>(null);
  private readonly _ended = new Subject<void>();

  readonly user = this._user.asReadonly();
  readonly userId = computed(() => this._user()?.id ?? null);
  readonly authenticated = computed(() => this._user() !== null);

  /** Emits when the session ends; requests in flight are cancelled by `authInterceptor`. */
  readonly ended = this._ended.asObservable();

  start(user: AuthUser): void {
    this._user.set(user);
  }

  update(changes: Partial<Pick<AuthUser, 'name' | 'email'>>): void {
    this._user.update((user) => (user ? { ...user, ...changes } : user));
  }

  end(): void {
    this._user.set(null);
    this._ended.next();
  }
}
