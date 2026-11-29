import { HttpInterceptorFn } from '@angular/common/http';

/**
 * Interceptor de Seguridad para enviar cookies HttpOnly (withCredentials: true)
 * Cumple la regla de seguridad Sección 11: Prohibido almacenar tokens de sesión en localStorage.
 */
export const securityCredentialsInterceptor: HttpInterceptorFn = (req, next) => {
  const secureReq = req.clone({
    withCredentials: true
  });
  return next(secureReq);
};
