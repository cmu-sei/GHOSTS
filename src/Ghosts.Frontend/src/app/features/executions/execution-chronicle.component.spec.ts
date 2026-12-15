import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ExecutionChronicleComponent } from './execution-chronicle.component';
import { ConfigService } from '../../core/services/config.service';
import { ExecutionChronicle } from '../../core/models/execution.model';

describe('ExecutionChronicleComponent', () => {
  const chronicle: ExecutionChronicle = {
    chronicleId: 'harbor-ttx-x1',
    scenarioChronicleId: 'harbor-ttx',
    recordRead: true,
    events: [
      { plannedEventId: 'pe-phish', title: 'Phishing email', phase: 'Initial access', time: 'T+10m', carrier: 'workflow',
        state: 'confirmed', how: 'Send email workflow', reference: 'ghosts-send-email', itemId: 11, itemStatus: 'Completed' },
      { plannedEventId: 'pe-browse', title: 'Staff browse the news', time: 'T+15m', carrier: 'npcAction',
        state: 'confirmed', how: 'Browse the web', reference: 'npc:BrowserFirefox', itemId: 12, itemStatus: 'Pending' },
      { plannedEventId: 'pe-call', title: 'Phone call to the SOC', time: 'T+30m', carrier: 'notGhosts' },
      { plannedEventId: 'pe-leak', title: 'Leaked memo', carrier: 'workflow', state: 'needsApproval', reference: 'ghosts-leak-memo' }
    ]
  };

  function render(body: ExecutionChronicle): HTMLElement {
    TestBed.configureTestingModule({
      imports: [ExecutionChronicleComponent],
      providers: [provideHttpClient(), provideHttpClientTesting(), { provide: ConfigService, useValue: { apiUrl: '/api' } }]
    });
    const fixture = TestBed.createComponent(ExecutionChronicleComponent);
    fixture.componentRef.setInput('executionId', 4);
    fixture.componentRef.setInput('executionRecord', body.chronicleId);
    fixture.detectChanges();
    TestBed.inject(HttpTestingController).expectOne('/api/executions/4/chronicle').flush(body);
    fixture.detectChanges();
    return fixture.nativeElement as HTMLElement;
  }

  function rows(el: HTMLElement): string[][] {
    return Array.from(el.querySelectorAll('tbody tr')).map(tr =>
      Array.from(tr.querySelectorAll('td')).map(td => td.textContent!.trim()));
  }

  it('names the execution record and the scenario record it came from', () => {
    const text = render(chronicle).querySelector('.source')!.textContent!;
    expect(text).toContain('harbor-ttx-x1');
    expect(text).toContain('harbor-ttx');
    expect(text).toContain('Mission Control');
  });

  it('shows how each event maps and its state', () => {
    const [phish, browse, call, leak] = rows(render(chronicle));
    expect(phish[3]).toBe('GHOSTS, by a workflow');
    expect(phish[4]).toContain('ghosts-send-email');
    expect(phish[6]).toBe('Completed');
    expect(browse[3]).toBe('GHOSTS, by an NPC action');
    expect(browse[4]).toContain('BrowserFirefox');
    expect(call[3]).toBe("Not GHOSTS'");
    expect(call[6]).toBe('');
    expect(leak[5]).toContain('waiting for approval');
    expect(leak[6]).toBe('Not scheduled');
  });

  it('says an event with no time is not scheduled, and why', () => {
    const how = 'Not scheduled: this event has no time, and GHOSTS carries out an event only at its time. Give it a time and GHOSTS will schedule it.';
    const [row] = rows(render({ ...chronicle, events: [{ plannedEventId: 'pe-memo', title: 'Memo', carrier: 'npcAction', state: 'needsApproval', how }] }));
    expect(row[0]).toBe('—');
    expect(row[4]).toBe(how);
    expect(row[5]).toBe('Not scheduled, waiting for a time');
  });

  it('says an event with a time GHOSTS refused is refused, not waiting for a time', () => {
    const how = "Refused: this event's time is before the start of the execution or can't be read, so GHOSTS will not carry it out. Give it a time at or after the start.";
    const [row] = rows(render({ ...chronicle, events: [{ plannedEventId: 'pe-memo', title: 'Memo', carrier: 'npcAction', state: 'needsApproval', how }] }));
    expect(row[4]).toBe(how);
    expect(row[5]).toBe('Refused, waiting for a time at or after the start');
  });

  it('says when Chronicle could not be read', () => {
    const el = render({ ...chronicle, recordRead: false, error: 'Chronicle could not be read: refused', events: [chronicle.events[0]] });
    expect(el.querySelector('.warning')!.textContent).toContain('refused');
    expect(rows(el).length).toBe(1);
  });
});
