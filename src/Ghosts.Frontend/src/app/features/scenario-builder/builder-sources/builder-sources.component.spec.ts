import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { provideHttpClientTesting } from '@angular/common/http/testing';
import { provideNoopAnimations } from '@angular/platform-browser/animations';
import { BuilderSourcesComponent } from './builder-sources.component';
import { ConfigService } from '../../../core/services/config.service';
import { ScenarioHubService } from '../../../core/services/scenario-hub.service';
import { NEVER } from 'rxjs';

describe('BuilderSourcesComponent', () => {
  function render(readOnly: boolean): HTMLElement {
    TestBed.configureTestingModule({
      imports: [BuilderSourcesComponent],
      providers: [
        provideHttpClient(), provideHttpClientTesting(), provideNoopAnimations(),
        { provide: ConfigService, useValue: { apiUrl: '/api' } },
        // No live hub in a unit test
        { provide: ScenarioHubService, useValue: { connect: () => Promise.resolve(), extractionProgress$: NEVER } }
      ]
    });
    const fixture = TestBed.createComponent(BuilderSourcesComponent);
    fixture.componentInstance.scenarioId = 7;
    fixture.componentInstance.readOnly = readOnly;
    fixture.detectChanges();
    return fixture.nativeElement as HTMLElement;
  }

  it('offers no way to add sources when read-only', () => {
    expect(render(true).querySelector('.add-sources-section')).toBeNull();
  });

  it('offers text, URL and file sources otherwise', () => {
    expect(render(false).querySelector('.add-sources-section')).not.toBeNull();
  });
});
