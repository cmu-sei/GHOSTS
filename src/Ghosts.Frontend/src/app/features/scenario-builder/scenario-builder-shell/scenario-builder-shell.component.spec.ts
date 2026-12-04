import { Component, Input } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { ActivatedRoute, convertToParamMap, provideRouter } from '@angular/router';
import { provideNoopAnimations } from '@angular/platform-browser/animations';
import { of } from 'rxjs';
import { ScenarioBuilderShellComponent } from './scenario-builder-shell.component';
import { BuilderSourcesComponent } from '../builder-sources/builder-sources.component';
import { BuilderConversationComponent } from '../builder-conversation/builder-conversation.component';
import { ScenarioService } from '../../../core/services/scenario.service';

@Component({ selector: 'app-builder-sources', template: '' })
class SourcesStub {
  @Input() scenarioId!: number;
  @Input() readOnly = false;
}

@Component({ selector: 'app-builder-conversation', template: '' })
class ConversationStub {
  @Input() scenarioId!: number;
  @Input() readOnly = false;
}

describe('ScenarioBuilderShellComponent', () => {
  function render(rights: string[]) {
    TestBed.configureTestingModule({
      imports: [ScenarioBuilderShellComponent],
      providers: [
        provideRouter([]),
        provideNoopAnimations(),
        { provide: ActivatedRoute, useValue: { snapshot: { paramMap: convertToParamMap({ id: '7' }) }, paramMap: of(convertToParamMap({ step: 'sources' })) } },
        { provide: ScenarioService, useValue: { getScenario: () => of({ id: 7, rights }) } }
      ]
    });
    TestBed.overrideComponent(ScenarioBuilderShellComponent, {
      remove: { imports: [BuilderSourcesComponent, BuilderConversationComponent] },
      add: { imports: [SourcesStub, ConversationStub] }
    });
    const fixture = TestBed.createComponent(ScenarioBuilderShellComponent);
    fixture.detectChanges();
    return fixture;
  }

  it('is read-only for a caller who can see but not edit the scenario', () => {
    const fixture = render(['view', 'viewExecutions', 'takePart']);
    const html = fixture.nativeElement as HTMLElement;
    expect(html.querySelector('.read-only-note')).not.toBeNull();
    const sources = fixture.debugElement.query(e => e.componentInstance instanceof SourcesStub).componentInstance as SourcesStub;
    expect(sources.readOnly).toBeTrue();
  });

  it('can be changed by an Owner or Editor', () => {
    const fixture = render(['view', 'edit']);
    expect((fixture.nativeElement as HTMLElement).querySelector('.read-only-note')).toBeNull();
    const sources = fixture.debugElement.query(e => e.componentInstance instanceof SourcesStub).componentInstance as SourcesStub;
    expect(sources.readOnly).toBeFalse();
  });
});
