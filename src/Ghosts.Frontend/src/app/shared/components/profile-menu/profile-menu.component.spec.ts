import { OverlayContainer } from '@angular/cdk/overlay';
import { provideHttpClient } from '@angular/common/http';
import { provideHttpClientTesting } from '@angular/common/http/testing';
import { Type } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { App } from '../../../app';
import { ConfigService } from '../../../core/services/config.service';
import { HelpService } from '../../../core/services/help.service';
import { MeService } from '../../../core/services/me.service';
import { ProfileMenuComponent } from './profile-menu.component';

describe('ProfileMenuComponent', () => {
  let overlay: HTMLElement;

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [ProfileMenuComponent, App],
      providers: [
        provideRouter([]), provideHttpClient(), provideHttpClientTesting(),
        { provide: ConfigService, useValue: { apiUrl: '/api', n8nApiUrl: '', grafanaUrl: '', getConfig: () => ({ apiUrl: '/api' }) } }
      ]
    }).compileComponents();
    TestBed.inject(MeService).me.set({
      mode: 'Local', signedIn: true, user: 'lee', displayName: 'Lee', roles: ['Administrator'], permissions: ['ManageUsers']
    });
    overlay = TestBed.inject(OverlayContainer).getContainerElement();
  });

  async function openMenu<T>(component: Type<T>) {
    const fixture = TestBed.createComponent(component);
    document.body.appendChild(fixture.nativeElement);
    fixture.detectChanges();
    const pill = (fixture.nativeElement as HTMLElement).querySelector<HTMLButtonElement>('.pill')!;
    pill.click();
    await settle(fixture);
    return { fixture, pill };
  }

  /** Renders, and waits out the menu's animation. Not whenStable: the app's first requests never finish under test. */
  async function settle(fixture: ComponentFixture<unknown>, ms = 0) {
    fixture.detectChanges();
    await new Promise(done => setTimeout(done, ms));
    fixture.detectChanges();
  }

  it('lists Guide first, under who you are and above Light or Dark mode', async () => {
    const { fixture } = await openMenu(ProfileMenuComponent);
    const panel = overlay.querySelector('.mat-mdc-menu-content')!;
    expect(panel.firstElementChild?.classList).toContain('who');
    const items = Array.from(panel.querySelectorAll('[mat-menu-item]')).map(i => i.textContent?.trim());
    expect(items[0]).toBe('Guide');
    expect(items[1]).toMatch(/^(Light|Dark) mode$/);
    expect(items).toContain('Sign out');
    expect(panel.querySelector('.guide-item i')?.classList).toContain('fa-circle-question');
    fixture.nativeElement.remove();
  });

  it('opens the Guide from the menu item', async () => {
    const { fixture } = await openMenu(ProfileMenuComponent);
    const help = TestBed.inject(HelpService);
    expect(help.open()).toBeFalse();
    overlay.querySelector<HTMLButtonElement>('.guide-item')!.click();
    expect(help.open()).toBeTrue();
    expect(help.section()).toBe('page');
    fixture.nativeElement.remove();
  });

  it('in the app, puts focus in the Guide search and gives it back to the pill on close', async () => {
    const { fixture, pill } = await openMenu(App);
    const app = fixture.nativeElement as HTMLElement;
    expect(app.querySelector('.bar .guide-item')).toBeNull(); // no separate Guide button in the top bar
    overlay.querySelector<HTMLButtonElement>('.guide-item')!.click();
    await settle(fixture, 300); // the menu's close animation
    expect(app.querySelector('.guide')).not.toBeNull();
    expect(document.activeElement).toBe(app.querySelector('.guide .search input'));
    document.dispatchEvent(new KeyboardEvent('keydown', { key: 'Escape' }));
    fixture.detectChanges();
    expect(app.querySelector('.guide')).toBeNull();
    expect(document.activeElement).toBe(pill);
    document.body.dispatchEvent(new KeyboardEvent('keydown', { key: '?', bubbles: true })); // the shell's own key
    fixture.detectChanges();
    expect(app.querySelector('.guide')).not.toBeNull();
    fixture.nativeElement.remove();
  });
});
