import { HttpErrorResponse, HttpInterceptorFn } from '@angular/common/http';
import { inject } from '@angular/core';
import { Router } from '@angular/router';
import { tap } from 'rxjs';
import { MeService } from './me.service';
import { currentAppPath } from './address';

let leaving = false;

/**
 * The API answers 401 without a session (or when it ran out): Keycloak mode leaves for Keycloak's sign-in, Local mode
 * shows the sign-in form, and either comes back to the page the person was on. /api/me and /api/auth/* are left
 * alone, so a failed sign-in can't loop.
 */
export const signInInterceptor: HttpInterceptorFn = (req, next) => {
  const me = inject(MeService);
  const router = inject(Router);
  return next(req).pipe(
    tap({
      error: (error: unknown) => {
        if (!(error instanceof HttpErrorResponse) || error.status !== 401) return;
        const path = new URL(req.url, document.baseURI).pathname;
        if (!path.includes('/api/') || path.endsWith('/api/me') || path.includes('/api/auth/')) return; // address-check: ok
        const returnUrl = currentAppPath();
        if (me.mode() === 'Keycloak' && !leaving) {
          leaving = true;
          location.assign(me.signInUrl(returnUrl));
        } else if (me.mode() === 'Local' && !returnUrl.startsWith('/login')) {
          router.navigate(['/login'], { queryParams: { returnUrl } });
        }
      }
    })
  );
};
