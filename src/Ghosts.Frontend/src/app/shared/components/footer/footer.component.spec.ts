import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { ConfigService } from '../../../core/services/config.service';
import { FooterComponent } from './footer.component';

describe('FooterComponent', () => {
  function render() {
    TestBed.configureTestingModule({
      imports: [FooterComponent],
      providers: [provideHttpClient(), provideHttpClientTesting(), { provide: ConfigService, useValue: { apiRootUrl: 'root/' } }]
    });
    const fixture = TestBed.createComponent(FooterComponent);
    fixture.detectChanges();
    const notice = () => {
      fixture.detectChanges();
      return (fixture.nativeElement as HTMLElement).querySelector('.notice')!.textContent!.replace(/\s+/g, ' ').trim();
    };
    return { http: TestBed.inject(HttpTestingController), notice };
  }

  // Whatever the API and the image say they are: the footer shows what it is given, so nothing here names a real release.
  const status = { version: 'the-version', versionFile: 'the-file', versionEnvironment: 'the-runtime', machines: 0, groups: 0, npcs: 0, created: '' };
  const apiCommit = 'api-commit';
  const uiCommit = 'ui-commit';

  it('shows the commits the API and the UI were built from, after the version', () => {
    const { http, notice } = render();
    http.expectOne('root/server').flush({ ...status, commit: apiCommit });
    http.expectOne('build.json').flush({ commit: uiCommit });

    expect(notice()).toContain(status.version);
    expect(notice()).toContain(`api ${apiCommit}`);
    expect(notice()).toContain(`ui ${uiCommit}`);
    expect(notice().indexOf(status.version)).toBeLessThan(notice().indexOf(apiCommit));
  });

  it('names no build when neither says its commit', () => {
    const { http, notice } = render();
    http.expectOne('root/server').flush(status);
    // No build.json: the answer is the page, not JSON
    http.expectOne('build.json').flush('<!doctype html>', { status: 200, statusText: 'OK' });

    expect(notice()).toContain(status.version);
    expect(notice()).not.toContain('api ');
    expect(notice()).not.toContain('ui ');
  });

  it('still shows the UI build when the API does not answer', () => {
    const { http, notice } = render();
    http.expectOne('root/server').flush('', { status: 500, statusText: 'Server Error' });
    http.expectOne('build.json').flush({ commit: uiCommit });

    expect(notice()).toContain(`ui ${uiCommit}`);
    expect(notice()).not.toContain('api ');
  });
});
