import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { provideRouter } from '@angular/router';
import { ExecutionsListComponent } from './executions-list.component';
import { ConfigService } from '../../core/services/config.service';
import { ExecutionSummary } from '../../core/models/execution.model';

describe('ExecutionsListComponent', () => {
  const execution = (id: number, extra: Partial<ExecutionSummary>): ExecutionSummary => ({
    id, name: `Execution ${id}`, status: 'Created', createdAt: '2026-12-07T09:00:00Z', scenarioName: 'Harbor TTX',
    eventCount: 0, snapshotCount: 0, rights: ['viewExecutions', 'run'], ...extra
  });

  function cards(executions: ExecutionSummary[]): HTMLElement[] {
    TestBed.configureTestingModule({
      imports: [ExecutionsListComponent],
      providers: [provideRouter([]), provideHttpClient(), provideHttpClientTesting(), { provide: ConfigService, useValue: { apiUrl: '/api' } }]
    });
    const fixture = TestBed.createComponent(ExecutionsListComponent);
    fixture.detectChanges();
    TestBed.inject(HttpTestingController).expectOne(r => r.url === '/api/executions').flush(executions);
    fixture.detectChanges();
    return Array.from((fixture.nativeElement as HTMLElement).querySelectorAll('mat-card'));
  }

  const labels = (card: HTMLElement) => Array.from(card.querySelectorAll('mat-card-actions button')).map(b => b.textContent!.trim());

  it('controls an execution made in GHOSTS here', () => {
    expect(labels(cards([execution(1, {})])[0])).toContain('Start');
  });

  it('shows where an execution from Mission Control came from, with no start, pause or stop here', () => {
    const [card] = cards([execution(2, { chronicleId: 'harbor-ttx-x1', scenarioChronicleId: 'harbor-ttx' })]);
    expect(card.querySelector('mat-card-subtitle')!.textContent).toContain('harbor-ttx-x1');
    expect(card.querySelector('.controlled-elsewhere')!.textContent).toContain('Mission Control');
    const buttons = labels(card);
    for (const control of ['Start', 'Pause', 'Stop', 'Cancel', 'Delete']) expect(buttons).not.toContain(control);
  });
});
