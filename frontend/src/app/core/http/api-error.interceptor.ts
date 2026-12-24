import { HttpContextToken, HttpErrorResponse, HttpInterceptorFn } from '@angular/common/http';
import { toast } from '@spartan-ng/brain/sonner';
import { catchError, throwError } from 'rxjs';

/** For requests whose caller shows the error itself. */
export const SKIP_ERROR_TOAST = new HttpContextToken<boolean>(() => false);

export function resolveHttpErrorMessage(error: HttpErrorResponse): string {
  if (error.status === 0) {
    return 'Não foi possível conectar ao servidor. Verifique sua conexão e tente novamente.';
  }

  const serverMessage =
    typeof error.error === 'object' && error.error !== null && 'message' in error.error
      ? String((error.error as { message?: unknown }).message ?? '').trim()
      : '';

  if (serverMessage) {
    return serverMessage;
  }

  if (error.status === 400 || error.status === 422) {
    return 'Revise os dados informados e tente novamente.';
  }
  if (error.status === 401 || error.status === 403) {
    return 'Sua sessão ou permissão não autoriza esta ação.';
  }
  if (error.status === 429) {
    return 'Muitas tentativas. Aguarde alguns minutos e tente de novo.';
  }
  if (error.status === 404) {
    return 'O registro solicitado não foi encontrado.';
  }
  if (error.status >= 500) {
    return 'Erro interno no servidor. Tente novamente em instantes.';
  }

  return 'Não foi possível concluir a solicitação.';
}

export const apiErrorInterceptor: HttpInterceptorFn = (req, next) =>
  next(req).pipe(
    catchError((error: unknown) => {
      if (error instanceof HttpErrorResponse && !req.context.get(SKIP_ERROR_TOAST)) {
        toast.error(resolveHttpErrorMessage(error));
      }
      return throwError(() => error);
    }),
  );
