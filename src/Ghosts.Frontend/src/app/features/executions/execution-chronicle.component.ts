import { ChangeDetectionStrategy, Component, OnInit, inject, input, signal } from '@angular/core';
import { MatButtonModule } from '@angular/material/button';
import { ExecutionService } from '../../core/services/execution.service';
import { ChronicleEventMapping, ExecutionChronicle } from '../../core/models/execution.model';

/**
 * Where an execution from Mission Control came from, and how each of its planned events maps in GHOSTS: by a workflow,
 * by an NPC action, or not GHOSTS' (another app's or a person's), with GHOSTS's assignment state and its item's state.
 */
@Component({
  selector: 'app-execution-chronicle',
  imports: [MatButtonModule],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <section class="chronicle">
      <header>
        <p class="source">
          From Mission Control: execution record <code>{{ executionRecord() }}</code>
          @if (chronicle()?.scenarioChronicleId) { of scenario record <code>{{ chronicle()?.scenarioChronicleId }}</code> }.
          Mission Control starts, pauses and ends it.
        </p>
        <button mat-stroked-button type="button" (click)="load()"><i class="fas fa-sync"></i> Refresh</button>
      </header>
      @if (error()) { <p class="error" role="alert">{{ error() }}</p> }
      @if (chronicle(); as c) {
        @if (!c.recordRead) {
          <p class="warning" role="status">{{ c.error || 'Chronicle could not be read.' }} Showing only the events GHOSTS carries out.</p>
        }
        <table class="events">
          <thead>
            <tr><th>Time</th><th>Phase</th><th>Event</th><th>Carried out by</th><th>How</th><th>Assignment</th><th>State</th></tr>
          </thead>
          <tbody>
            @for (e of c.events; track e.plannedEventId) {
              <tr [class.not-ours]="e.carrier === 'notGhosts'">
                <td>{{ e.time || '—' }}</td>
                <td>{{ e.phase || '' }}</td>
                <td>{{ e.title }} <span class="id">{{ e.plannedEventId }}</span></td>
                <td class="carrier">{{ carrierLabel(e) }}</td>
                <td>{{ howLabel(e) }}</td>
                <td>{{ stateLabel(e) }}</td>
                <td>{{ e.itemStatus || (e.carrier === 'notGhosts' ? '' : 'Not scheduled') }}</td>
              </tr>
            } @empty {
              <tr><td colspan="7" class="empty">The record has no planned events.</td></tr>
            }
          </tbody>
        </table>
      }
    </section>
  `,
  styles: [`
    .chronicle header { display: flex; justify-content: space-between; align-items: baseline; gap: 16px; }
    .source, .empty, .id { color: var(--gh-muted); }
    .id { font-size: 12px; margin-left: 6px; }
    .warning { color: var(--gh-warn); }
    .error { color: var(--gh-bad); }
    .events { width: 100%; border-collapse: collapse; margin-top: 12px; }
    .events th, .events td { text-align: left; padding: 8px; border-bottom: 1px solid var(--gh-line); }
    .events th { font-size: 12px; font-weight: 500; color: var(--gh-muted); }
    .not-ours td { color: var(--gh-muted); }
  `]
})
export class ExecutionChronicleComponent implements OnInit {
  private readonly executionService = inject(ExecutionService);

  readonly executionId = input.required<number>();
  readonly executionRecord = input.required<string>();

  protected readonly chronicle = signal<ExecutionChronicle | null>(null);
  protected readonly error = signal<string | null>(null);

  ngOnInit(): void {
    this.load();
  }

  protected load(): void {
    this.executionService.getChronicle(this.executionId()).subscribe({
      next: (chronicle) => {
        this.chronicle.set(chronicle);
        this.error.set(null);
      },
      error: () => this.error.set('How the events map could not be loaded.')
    });
  }

  protected carrierLabel(e: ChronicleEventMapping): string {
    switch (e.carrier) {
      case 'workflow': return 'GHOSTS, by a workflow';
      case 'npcAction': return 'GHOSTS, by an NPC action';
      default: return "Not GHOSTS'";
    }
  }

  protected howLabel(e: ChronicleEventMapping): string {
    if (e.carrier === 'notGhosts') return '';
    if (e.carrier === 'npcAction') {
      const handler = e.reference?.startsWith('npc:') ? e.reference.slice(4) : null;
      return handler ? `${e.how ?? 'NPC action'} (${handler})` : (e.how ?? "The execution's NPCs");
    }
    return e.reference ? `${e.how ?? 'Workflow'} (${e.reference})` : (e.how ?? 'Workflow');
  }

  protected stateLabel(e: ChronicleEventMapping): string {
    switch (e.state) {
      case 'confirmed': return 'Confirmed';
      case 'proposed': return 'Proposed, waiting for a person to confirm';
      // With no reference nothing was drafted: the event has no time GHOSTS can keep, and its how says so.
      case 'needsApproval':
        if (e.reference) return 'Drafted workflow, waiting for approval';
        return e.how?.startsWith('Refused:') ? 'Refused, waiting for a time at or after the start' : 'Not scheduled, waiting for a time';
      default: return '';
    }
  }
}
