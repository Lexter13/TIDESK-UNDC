import { inject } from '@angular/core';
import { CanActivateFn, Router } from '@angular/router';
import { AuthService } from '../services/auth.service';
import { TideskRole } from '../models/tidesk.models';

export const roleGuard = (allowedRoles: TideskRole[]): CanActivateFn => {
  return () => {
    const auth = inject(AuthService);
    const router = inject(Router);
    const user = auth.currentUser;

    if (!user) {
      return router.createUrlTree(['/login']);
    }

    if (!allowedRoles.includes(user.role)) {
      return router.createUrlTree([user.role === 'solicitante' ? '/solicitante' : '/soporte']);
    }

    return true;
  };
};
