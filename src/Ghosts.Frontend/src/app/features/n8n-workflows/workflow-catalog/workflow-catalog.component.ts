import { ChangeDetectionStrategy, Component, OnInit, computed, inject, signal } from '@angular/core';
import { DatePipe, JsonPipe } from '@angular/common';
import { HttpErrorResponse } from '@angular/common/http';
import { MatButtonModule } from '@angular/material/button';
import { MatCardModule } from '@angular/material/card';
import { N8nWorkflowService } from '../../../core/services';
import { WorkflowCatalogEntry, WorkflowDraft } from '../../../core/models';

/**
 * The workflow catalog GHOSTS matches Chronicle's events against, and the workflows a model drafted for events nothing
 * in it fits. A draft waits here: approving it imports it into n8n and adds it to the catalog; rejecting it sets it
 * aside. Nothing a model drafted runs before a person approves it. An approved draft whose assignment Chronicle did
 * not confirm stays listed with the action that confirms it, since its event is not carried out until then.
 */
@Component({
  selector: 'app-workflow-catalog',
  imports: [DatePipe, JsonPipe, MatButtonModule, MatCardModule],
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './workflow-catalog.component.html',
  styleUrls: ['./workflow-catalog.component.scss']
})
export class WorkflowCatalogComponent implements OnInit {
  private readonly workflows = inject(N8nWorkflowService);

  protected readonly catalog = signal<WorkflowCatalogEntry[]>([]);
  protected readonly drafts = signal<WorkflowDraft[]>([]);
  protected readonly error = signal<string | null>(null);
  /** The draft whose workflow is open, with its body. */
  protected readonly open = signal<WorkflowDraft | null>(null);
  /** A draft being approved or rejected, so its buttons wait. */
  protected readonly busy = signal<string | null>(null);

  protected readonly waiting = computed(() => this.drafts().filter(d => d.status === 'Pending'));
  protected readonly decided = computed(() => this.drafts().filter(d => d.status !== 'Pending'));
  /** Approved and in n8n, but Chronicle did not take the assignment's confirmation: approving again sends only that. */
  protected readonly unconfirmed = computed(() => this.drafts().filter(d => d.status === 'Approved' && !d.assignmentConfirmedAt));

  ngOnInit(): void {
    this.load();
  }

  protected load(): void {
    this.workflows.getCatalog().subscribe({
      next: (catalog) => this.catalog.set(catalog),
      error: () => this.error.set('The workflow catalog could not be loaded.')
    });
    this.workflows.getDrafts().subscribe({
      next: (drafts) => this.drafts.set(drafts),
      error: () => this.error.set('The drafted workflows could not be loaded.')
    });
  }

  protected view(draft: WorkflowDraft): void {
    if (this.open()?.id === draft.id) {
      this.open.set(null);
      return;
    }
    this.workflows.getDraft(draft.id).subscribe({
      next: (full) => this.open.set(full),
      error: () => this.error.set(`The draft ${draft.name} could not be loaded.`)
    });
  }

  protected approve(draft: WorkflowDraft): void {
    this.decide(draft, this.workflows.approveDraft(draft.id));
  }

  protected reject(draft: WorkflowDraft): void {
    if (!confirm(`Reject the drafted workflow "${draft.name}"? GHOSTS will stop carrying out "${draft.eventTitle}".`)) return;
    this.decide(draft, this.workflows.rejectDraft(draft.id));
  }

  protected handles(entry: Partial<WorkflowCatalogEntry> | null): string {
    return (entry?.handles ?? []).map(h => [h.channel, h.action].filter(x => x).join(' ') || 'background').join(', ');
  }

  protected inputs(entry: Partial<WorkflowCatalogEntry> | null): string {
    return (entry?.inputs ?? []).map(i => i.required ? i.name : `${i.name}?`).join(', ');
  }

  private decide(draft: WorkflowDraft, call: ReturnType<N8nWorkflowService['approveDraft']>): void {
    this.busy.set(draft.id);
    this.error.set(null);
    call.subscribe({
      next: (decided) => {
        this.drafts.update(list => list.map(d => d.id === decided.id ? decided : d));
        if (this.open()?.id === decided.id) this.open.set(null);
        this.busy.set(null);
        if (decided.status === 'Approved') this.load();
      },
      error: (e: HttpErrorResponse) => {
        this.error.set(e.error?.error ?? `The draft ${draft.name} could not be decided (${e.status}).`);
        this.busy.set(null);
      }
    });
  }
}
