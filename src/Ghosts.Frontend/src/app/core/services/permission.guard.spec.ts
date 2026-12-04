import { TestBed } from '@angular/core/testing';
import { Router, UrlTree, provideRouter } from '@angular/router';
import { provideHttpClient } from '@angular/common/http';
import { requirePermission } from './permission.guard';
import { MeService } from './me.service';

describe('requirePermission', () => {
  function run(permissions: string[] | null): boolean | UrlTree {
    TestBed.configureTestingModule({ providers: [provideRouter([]), provideHttpClient()] });
    if (permissions) {
      TestBed.inject(MeService).me.set({ mode: 'Local', signedIn: true, user: 'u', displayName: 'u', roles: [], permissions });
    }
    return TestBed.runInInjectionContext(() => requirePermission('ViewMachines')({} as never, {} as never)) as boolean | UrlTree;
  }

  it('lets a caller with the permission in', () => {
    expect(run(['ViewMachines'])).toBeTrue();
  });

  it('sends a caller without it to the no-access page', () => {
    const result = run(['ViewAttack']);
    expect(result instanceof UrlTree).toBeTrue();
    expect(TestBed.inject(Router).serializeUrl(result as UrlTree)).toBe('/no-access');
  });

  it('lets everyone in when the API could not say', () => {
    expect(run(null)).toBeTrue();
  });
});
