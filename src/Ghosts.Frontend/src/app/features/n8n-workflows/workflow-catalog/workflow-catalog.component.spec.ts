import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { WorkflowCatalogComponent } from './workflow-catalog.component';
import { ConfigService } from '../../../core/services/config.service';
import { WorkflowCatalogEntry, WorkflowDraft } from '../../../core/models';

describe('WorkflowCatalogComponent', () => {
  const catalog: WorkflowCatalogEntry[] = [
    { workflow: 'ghosts-send-email.json', ref: 'ghosts-send-email', name: 'Send email', description: 'Sends an email as the NPC.',
      handles: [{ channel: 'email', action: 'send' }], inputs: [{ name: 'from', required: true, description: '' }] }
  ];
  const draft = (id: string, status: WorkflowDraft['status']): WorkflowDraft => ({
    id, chronicleId: 'harbor-ttx', plannedEventId: 'pe-leak', eventTitle: 'Leaked memo', ref: 'ghosts-leak-memo', name: 'Leak a memo',
    status, createdAt: '2026-12-07T09:00:00Z', assignmentConfirmedAt: status === 'Approved' ? '2026-12-07T09:05:00Z' : null, catalog: { description: 'Posts a memo.', handles: [{ channel: 'file', action: 'drop' }], inputs: [] }
  });

  let backend: HttpTestingController;

  function render(drafts: WorkflowDraft[]) {
    TestBed.configureTestingModule({
      imports: [WorkflowCatalogComponent],
      providers: [provideHttpClient(), provideHttpClientTesting(), { provide: ConfigService, useValue: { apiUrl: '/api' } }]
    });
    const fixture = TestBed.createComponent(WorkflowCatalogComponent);
    fixture.detectChanges();
    backend = TestBed.inject(HttpTestingController);
    backend.expectOne('/api/animations/workflows/catalog').flush(catalog);
    backend.expectOne('/api/animations/workflows/drafts').flush(drafts);
    fixture.detectChanges();
    return fixture;
  }

  function button(el: HTMLElement, label: string): HTMLButtonElement {
    return Array.from(el.querySelectorAll('button')).find(b => b.textContent!.trim() === label)!;
  }

  it('lists the catalog and the drafts waiting for approval', () => {
    const el = render([draft('d1', 'Pending'), draft('d2', 'Rejected')]).nativeElement as HTMLElement;
    expect(el.querySelector('.catalog tbody')!.textContent).toContain('Send email');
    expect(el.querySelector('.catalog tbody')!.textContent).toContain('email send');
    expect(el.querySelectorAll('.draft').length).toBe(1);
    expect(el.querySelector('.draft')!.textContent).toContain('Leaked memo');
    expect(el.querySelector('.decided')!.textContent).toContain('Rejected');
  });

  it('lists the workflows no event starts, which have no ref, each once', () => {
    catalog.push(
      { workflow: 'GHOSTS NPC Chat.json', ref: null, name: 'NPC Chat', description: 'Chat with an NPC.', handles: [], inputs: [] },
      { workflow: 'GHOSTS Real-time Chat.json', ref: null, name: 'Real-time Chat', description: 'Chat live.', handles: [], inputs: [] });
    try {
      const el = render([]).nativeElement as HTMLElement;
      expect(el.querySelectorAll('.catalog tbody tr').length).toBe(3);
    } finally {
      catalog.splice(1);
    }
  });

  it('approves a draft and reloads the catalog it joins', () => {
    const fixture = render([draft('d1', 'Pending')]);
    button(fixture.nativeElement, 'Approve').click();
    backend.expectOne(r => r.method === 'POST' && r.url === '/api/animations/workflows/drafts/d1/approve').flush(draft('d1', 'Approved'));
    backend.expectOne('/api/animations/workflows/catalog').flush(catalog);
    backend.expectOne('/api/animations/workflows/drafts').flush([draft('d1', 'Approved')]);
    fixture.detectChanges();
    expect((fixture.nativeElement as HTMLElement).querySelectorAll('.draft').length).toBe(0);
    backend.verify();
  });

  it('rejects a draft after asking', () => {
    spyOn(window, 'confirm').and.returnValue(true);
    const fixture = render([draft('d1', 'Pending')]);
    button(fixture.nativeElement, 'Reject').click();
    backend.expectOne(r => r.method === 'POST' && r.url === '/api/animations/workflows/drafts/d1/reject').flush(draft('d1', 'Rejected'));
    fixture.detectChanges();
    expect((fixture.nativeElement as HTMLElement).querySelector('.decided')!.textContent).toContain('Rejected');
    backend.verify();
  });

  it('offers to confirm the assignment of an approved draft Chronicle did not take, and stops when it has', () => {
    // n8n took the workflow, then Chronicle failed: after a reload the draft is Approved with no confirmation.
    const fixture = render([{ ...draft('d1', 'Approved'), assignmentConfirmedAt: null }]);
    const el = fixture.nativeElement as HTMLElement;
    expect(el.querySelector('.unconfirmed')!.textContent).toContain('Chronicle has not confirmed its assignment');

    button(el, 'Confirm assignment').click();
    backend.expectOne(r => r.method === 'POST' && r.url === '/api/animations/workflows/drafts/d1/approve').flush(draft('d1', 'Approved'));
    backend.expectOne('/api/animations/workflows/catalog').flush(catalog);
    backend.expectOne('/api/animations/workflows/drafts').flush([draft('d1', 'Approved')]);
    fixture.detectChanges();

    expect(el.querySelector('.unconfirmed')).toBeNull();
    backend.verify();
  });

  it('shows why approving failed', () => {
    const fixture = render([draft('d1', 'Pending')]);
    button(fixture.nativeElement, 'Approve').click();
    backend.expectOne('/api/animations/workflows/drafts/d1/approve')
      .flush({ error: 'n8n is not configured' }, { status: 409, statusText: 'Conflict' });
    fixture.detectChanges();
    expect((fixture.nativeElement as HTMLElement).querySelector('.error')!.textContent).toContain('n8n is not configured');
  });
});
