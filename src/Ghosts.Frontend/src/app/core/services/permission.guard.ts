import { inject } from '@angular/core';
import { CanActivateFn, Router } from '@angular/router';
import { MeService } from './me.service';

/**
 * A page that needs one of these permissions. MeService is loaded before the first navigation, so this only reads it.
 * Without the permission, the "You don't have access" page instead of a page whose calls would all be refused. It
 * hides, it doesn't protect: the API decides.
 */
export function requirePermission(...permissions: string[]): CanActivateFn {
  return () => {
    const me = inject(MeService);
    return permissions.some(p => me.can(p)) || inject(Router).createUrlTree(['/no-access']);
  };
}
