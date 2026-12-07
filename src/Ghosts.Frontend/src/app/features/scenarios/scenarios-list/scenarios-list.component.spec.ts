import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { provideRouter } from '@angular/router';
import { ScenariosListComponent } from './scenarios-list.component';
import { ConfigService } from '../../../core/services/config.service';
import { Scenario } from '../../../core/models';

describe('ScenariosListComponent', () => {
  const scenario = (id: number, extra: Partial<Scenario>): Scenario => ({
    id, name: `Scenario ${id}`, description: '', createdAt: new Date(), updatedAt: new Date(), rights: ['view', 'run', 'manage'],
    publishedAt: new Date(), ...extra
  });

  function render(scenarios: Scenario[]): HTMLElement {
    TestBed.configureTestingModule({
      imports: [ScenariosListComponent],
      providers: [provideRouter([]), provideHttpClient(), provideHttpClientTesting(), { provide: ConfigService, useValue: { apiUrl: '/api' } }]
    });
    const fixture = TestBed.createComponent(ScenariosListComponent);
    fixture.detectChanges();
    TestBed.inject(HttpTestingController).expectOne('/api/scenarios').flush(scenarios);
    fixture.detectChanges();
    return fixture.nativeElement as HTMLElement;
  }

  function labels(card: Element): string[] {
    return Array.from(card.querySelectorAll('mat-card-actions button')).map(b => b.textContent!.trim());
  }

  it('says scenarios are built in Mission Control and offers no way to create, edit or delete one', () => {
    const el = render([scenario(1, {})]);
    expect(el.querySelector('.built-elsewhere')!.textContent).toContain('Mission Control');
    expect(el.textContent).not.toContain('New Scenario');
    expect(labels(el.querySelector('mat-card')!)).toEqual(['View', 'Execute']);
  });

  it('marks a scenario from Mission Control and gives it no Execute button', () => {
    const card = render([scenario(2, { chronicleId: 'harbor-ttx' })]).querySelector('mat-card')!;
    expect(card.querySelector('.source-badge')!.textContent).toContain('Mission Control');
    expect(labels(card)).toEqual(['View']);
  });
});
