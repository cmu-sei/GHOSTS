import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { RangerApp } from '../../../core/services/apps.service';
import { ConfigService } from '../../../core/services/config.service';
import { AppSwitcherComponent } from './app-switcher.component';

const control: RangerApp = { id: 'mission-control', name: 'Mission Control', url: 'http://localhost:4310' };
const chronicle: RangerApp = { id: 'chronicle', name: 'Chronicle' };
const ghosts: RangerApp = { id: 'ghosts', name: 'GHOSTS', url: 'http://localhost:4345' };

async function render() {
  TestBed.configureTestingModule({
    providers: [provideHttpClient(), provideHttpClientTesting(), { provide: ConfigService, useValue: { apiUrl: '/api' } }]
  });
  const fixture = TestBed.createComponent(AppSwitcherComponent);
  fixture.componentRef.setInput('self', 'ghosts');
  fixture.detectChanges();
  return { root: fixture.nativeElement as HTMLElement, http: TestBed.inject(HttpTestingController), settle: () => fixture.detectChanges() };
}

const names = (root: HTMLElement) => [...root.querySelectorAll('.row .name')].map(n => n.textContent?.trim());

describe('AppSwitcherComponent', () => {
  it('lists the other apps that have a URL', async () => {
    const { root, http, settle } = await render();
    http.expectOne('/api/apps').flush([control, chronicle, ghosts]);
    settle();
    root.querySelector<HTMLButtonElement>('button.dots')!.click();
    settle();

    expect(names(root)).toEqual(['Mission Control']);
    expect(root.querySelector('a.row')!.getAttribute('href')).toBe('http://localhost:4310');
    expect(root.querySelector('a.row')!.getAttribute('target')).toBe('_blank');
    expect(root.querySelector('a.row')!.getAttribute('rel')).toBe('noopener');
  });

  it('is hidden when no other app has a URL', async () => {
    const { root, http, settle } = await render();
    http.expectOne('/api/apps').flush([chronicle, ghosts]);
    settle();
    expect(root.querySelector('button.dots')).toBeNull();
  });

  it('is hidden when the API cannot say', async () => {
    const { root, http, settle } = await render();
    http.expectOne('/api/apps').flush('', { status: 500, statusText: 'Server Error' });
    settle();
    expect(root.querySelector('button.dots')).toBeNull();
  });

  it('closes on Escape, a click opens it again and keeps it open', async () => {
    const { root, http, settle } = await render();
    http.expectOne('/api/apps').flush([control]);
    settle();
    const button = root.querySelector<HTMLButtonElement>('button.dots')!;
    button.click();
    settle();
    expect(button.getAttribute('aria-expanded')).toBe('true');

    root.dispatchEvent(new MouseEvent('mouseleave'));
    await new Promise(r => setTimeout(r, 250));
    settle();
    expect(root.querySelector('nav.menu')).not.toBeNull();

    button.dispatchEvent(new KeyboardEvent('keydown', { key: 'Escape', bubbles: true }));
    settle();
    expect(root.querySelector('nav.menu')).toBeNull();
  });
});
