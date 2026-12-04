import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { provideHttpClientTesting } from '@angular/common/http/testing';
import { provideRouter } from '@angular/router';
import { App } from './app';
import { MeService } from './core/services/me.service';
import { ConfigService } from './core/services/config.service';

describe('App', () => {
  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [App],
      providers: [
        provideRouter([]), provideHttpClient(), provideHttpClientTesting(),
        { provide: ConfigService, useValue: { apiUrl: '/api', n8nApiUrl: '', grafanaUrl: '', getConfig: () => ({ apiUrl: '/api' }) } }
      ]
    }).compileComponents();
  });

  it('should create the app', () => {
    const fixture = TestBed.createComponent(App);
    expect(fixture.componentInstance).toBeTruthy();
  });

  it('shows the GHOSTS top bar, with tabs by permission', () => {
    TestBed.inject(MeService).me.set({
      mode: 'Local', signedIn: true, user: 'lee', displayName: 'Lee', roles: ['Integration'],
      permissions: ['ReadNpcRecords', 'RecordNpcActivity', 'ViewAttack']
    });
    const fixture = TestBed.createComponent(App);
    fixture.detectChanges();
    const compiled = fixture.nativeElement as HTMLElement;
    expect(compiled.querySelector('.brand')?.textContent).toContain('GHOSTS');
    const tabs = Array.from(compiled.querySelectorAll('.tabs a.tab')).map(t => t.textContent?.trim());
    expect(tabs).toContain('Scenarios');
    expect(tabs).not.toContain('Workflows');
    expect(tabs).not.toContain('Timelines');
  });
});
