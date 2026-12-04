import { TestBed } from '@angular/core/testing';
import { HttpClient, provideHttpClient, withInterceptors } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { Router, provideRouter } from '@angular/router';
import { signInInterceptor } from './sign-in.interceptor';
import { Me, MeService } from './me.service';
import { localPath } from '../../features/login/login.component';

describe('signInInterceptor', () => {
  let http: HttpClient;
  let backend: HttpTestingController;
  let router: Router;

  function setup(mode: Me['mode']): void {
    TestBed.configureTestingModule({
      providers: [provideRouter([]), provideHttpClient(withInterceptors([signInInterceptor])), provideHttpClientTesting()]
    });
    TestBed.inject(MeService).me.set({ mode, signedIn: false, user: null, displayName: null, roles: [], permissions: [] });
    http = TestBed.inject(HttpClient);
    backend = TestBed.inject(HttpTestingController);
    router = TestBed.inject(Router);
    spyOn(router, 'navigate').and.resolveTo(true);
  }

  function fail(url: string): void {
    http.get(url).subscribe({ error: () => undefined });
    backend.expectOne(url).flush(null, { status: 401, statusText: 'Unauthorized' });
  }

  it('shows the sign-in form on a 401 in Local mode', () => {
    setup('Local');
    fail('/api/machines');
    expect(router.navigate).toHaveBeenCalledWith(['/login'], jasmine.objectContaining({ queryParams: jasmine.any(Object) }));
  });

  it('leaves /api/me and /api/auth alone, so sign-in cannot loop', () => {
    setup('Local');
    fail('/api/me');
    fail('/api/auth/login');
    expect(router.navigate).not.toHaveBeenCalled();
  });

  it('does nothing in None mode', () => {
    setup('None');
    fail('/api/machines');
    expect(router.navigate).not.toHaveBeenCalled();
  });
});

describe('localPath', () => {
  it('only returns to this site', () => {
    expect(localPath('/scenarios?x=1')).toBe('/scenarios?x=1');
    expect(localPath(null)).toBe('/');
    expect(localPath('https://evil.example/')).toBe('/');
    expect(localPath('//evil.example/')).toBe('/');
  });
});
