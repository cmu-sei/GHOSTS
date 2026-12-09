import { provideHttpClient } from '@angular/common/http';
import { provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { ConfigService } from '../../../core/services/config.service';
import { NavigationComponent } from './navigation.component';

describe('NavigationComponent', () => {
  function render() {
    const fixture = TestBed.createComponent(NavigationComponent);
    fixture.detectChanges();
    return fixture;
  }

  beforeEach(() => TestBed.configureTestingModule({
    providers: [
      provideRouter([]), provideHttpClient(), provideHttpClientTesting(),
      { provide: ConfigService, useValue: { apiUrl: '/api', n8nApiUrl: '', grafanaUrl: '', getConfig: () => ({ apiUrl: '/api' }) } }
    ]
  }));

  it('starts with the app switcher, then the name, whose ghost shows until it has gone', () => {
    const first = render();
    const bar = first.nativeElement.querySelector('header.bar') as HTMLElement;
    expect(bar.children[0].tagName.toLowerCase()).toBe('app-switcher');
    expect(bar.children[1].classList).toContain('brand');
    expect(bar.children[1].textContent).toContain('GHOSTS');

    const ghost = bar.querySelector('.haunt') as HTMLElement;
    expect(ghost).not.toBeNull();
    expect(ghost.getAttribute('aria-hidden')).toBe('true');

    // The drift's own end bubbles up and is not the end
    ghost.querySelector('.ghost')!.dispatchEvent(new Event('animationend', { bubbles: true }));
    first.detectChanges();
    expect(first.nativeElement.querySelector('.haunt')).not.toBeNull();

    ghost.dispatchEvent(new Event('animationend'));
    first.detectChanges();
    expect(first.nativeElement.querySelector('.haunt')).toBeNull();
  });
});
