import { Component, OnInit, OnDestroy, computed, inject, signal, NgZone } from '@angular/core';
import { CommonModule, DatePipe } from '@angular/common';
import { FormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { MatCardModule } from '@angular/material/card';
import { MatButtonModule } from '@angular/material/button';
import { MatSelectModule } from '@angular/material/select';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatInputModule } from '@angular/material/input';
import { MatProgressSpinnerModule } from '@angular/material/progress-spinner';
import { MatSnackBar, MatSnackBarModule } from '@angular/material/snack-bar';
import { ChangeDetectionStrategy } from '@angular/core';
import * as signalR from '@microsoft/signalr';
import { N8nWorkflowService } from '../../../core/services';
import { N8nWorkflow } from '../../../core/models';
import { ConfigService } from '../../../core/services/config.service';
import { WorkflowCatalogComponent } from '../workflow-catalog/workflow-catalog.component';

const CRON_EXPRESSION = /^(@(yearly|annually|monthly|weekly|daily|hourly|reboot))|((\S+\s+){4,5}\S+)$/i;
const MAX_LOG_ENTRIES = 50;

interface WorkflowExecution {
  workflowId: string;
  workflowName: string;
  timestamp: Date;
  success: boolean;
  statusCode?: number;
  error?: string;
}

@Component({
  selector: 'app-n8n-workflow-runner',
  standalone: true,
  imports: [
    WorkflowCatalogComponent,
    CommonModule,
    ReactiveFormsModule,
    MatCardModule,
    MatButtonModule,
    MatSelectModule,
    MatFormFieldModule,
    MatProgressSpinnerModule,
    MatSnackBarModule,
    MatInputModule,
    DatePipe
  ],
  templateUrl: './n8n-workflow-runner.component.html',
  styleUrls: ['./n8n-workflow-runner.component.scss'],
  changeDetection: ChangeDetectionStrategy.OnPush
})
export class N8nWorkflowRunnerComponent implements OnInit, OnDestroy {
  private readonly workflowService = inject(N8nWorkflowService);
  private readonly fb = inject(FormBuilder);
  private readonly snackBar = inject(MatSnackBar);
  private readonly configService = inject(ConfigService);
  private readonly zone = inject(NgZone);
  private connection?: signalR.HubConnection;

  protected readonly workflows = signal<N8nWorkflow[]>([]);
  protected readonly loadingWorkflows = signal(false);
  protected readonly loadError = signal<string | null>(null);
  protected readonly lastUpdated = signal<Date | null>(null);
  protected readonly executing = signal(false);
  protected readonly stoppingWorkflowId = signal<string | null>(null);
  protected readonly executions = signal<WorkflowExecution[]>([]);
  protected readonly hubConnected = signal(false);

  protected readonly webhookWorkflows = computed(() =>
    this.workflows().filter(workflow => workflow.triggerType === 'webhook' && workflow.active)
  );

  protected readonly runForm = this.fb.group({
    workflowId: [null as string | number | null, Validators.required],
    cronSchedule: [
      '*/5 * * * *',
      [Validators.required, Validators.pattern(CRON_EXPRESSION)]
    ]
  });

  ngOnInit(): void {
    this.loadWorkflows();
    this.connectHub();
  }

  ngOnDestroy(): void {
    this.connection?.stop();
  }

  protected loadWorkflows(forceRefresh = false): void {
    this.loadingWorkflows.set(true);
    this.loadError.set(null);

    this.workflowService.getActiveWorkflows(forceRefresh).subscribe({
      next: (workflows) => {
        this.workflows.set(workflows);
        this.lastUpdated.set(new Date());

        const webhookWorkflows = this.webhookWorkflows();
        const initialWorkflow = webhookWorkflows.length > 0 ? webhookWorkflows[0] : null;
        if (!this.runForm.value.workflowId || !this.isWorkflowSelectable(this.runForm.value.workflowId)) {
          this.runForm.patchValue({ workflowId: initialWorkflow?.id ?? null });
        }

        this.loadingWorkflows.set(false);
      },
      error: (err) => {
        this.loadError.set(err?.message || 'Failed to load workflows');
        this.loadingWorkflows.set(false);
      }
    });
  }

  protected refreshWorkflows(): void {
    this.loadWorkflows(true);
  }

  protected runWorkflow(): void {
    if (this.runForm.invalid) {
      this.snackBar.open('Workflow and schedule are required', 'Close', { duration: 3000 });
      return;
    }

    const workflowId = this.runForm.value.workflowId;
    const cronSchedule = this.runForm.value.cronSchedule?.trim();
    const selectedWorkflow = this.findWorkflowById(workflowId);

    if (!workflowId) {
      this.snackBar.open('Invalid workflow selected', 'Close', { duration: 3000 });
      return;
    }

    if (!cronSchedule) {
      this.snackBar.open('Please provide a cron schedule', 'Close', { duration: 3000 });
      return;
    }

    if (selectedWorkflow?.triggerType !== 'webhook') {
      this.snackBar.open('Only webhook workflows can be scheduled', 'Close', { duration: 4000 });
      return;
    }

    if (!selectedWorkflow.webhookUrl) {
      this.snackBar.open('Selected workflow is missing a webhook URL', 'Close', { duration: 4000 });
      return;
    }

    this.executing.set(true);

    this.workflowService.runWorkflow(workflowId, cronSchedule, selectedWorkflow.webhookUrl).subscribe({
      next: () => {
        this.updateWorkflowRunningState(workflowId, true);
        this.snackBar.open('Workflow schedule saved', 'Close', { duration: 4000 });
      },
      error: (err) => {
        this.snackBar.open(
          err?.message || 'Failed to trigger workflow',
          'Close',
          { duration: 5000 }
        );
        this.executing.set(false);
      },
      complete: () => {
        this.executing.set(false);
      }
    });
  }

  protected stopWorkflow(workflowId: string | number): void {
    const id = String(workflowId);
    this.stoppingWorkflowId.set(id);

    this.workflowService.stopWorkflow(workflowId).subscribe({
      next: () => {
        this.updateWorkflowRunningState(workflowId, false);
        this.snackBar.open('Workflow schedule stopped', 'Close', { duration: 4000 });
      },
      error: (err) => {
        this.snackBar.open(
          err?.message || 'Failed to stop workflow',
          'Close',
          { duration: 5000 }
        );
        this.stoppingWorkflowId.set(null);
      },
      complete: () => {
        this.stoppingWorkflowId.set(null);
      }
    });
  }

  protected clearLog(): void {
    this.executions.set([]);
  }

  private connectHub(): void {
    this.zone.runOutsideAngular(() => {
      this.connection = new signalR.HubConnectionBuilder()
        .withUrl(`${this.configService.apiUrl}/hubs/activities`, {
          withCredentials: false
        })
        .configureLogging(signalR.LogLevel.Warning)
        .withAutomaticReconnect()
        .build();

      this.connection.onreconnecting(() => {
        this.zone.run(() => this.hubConnected.set(false));
      });
      this.connection.onreconnected(() => {
        this.zone.run(() => this.hubConnected.set(true));
      });
      this.connection.onclose(() => {
        this.zone.run(() => this.hubConnected.set(false));
      });

      this.connection.on('workflow-executed', (event: { workflowId: string; timestamp: string; success: boolean; statusCode?: number; error?: string }) => {
        this.zone.run(() => {
          const workflowName = this.workflows().find(w => String(w.id) === String(event.workflowId))?.name ?? `Workflow ${event.workflowId}`;
          const entry: WorkflowExecution = {
            workflowId: event.workflowId,
            workflowName,
            timestamp: new Date(event.timestamp),
            success: event.success,
            statusCode: event.statusCode,
            error: event.error
          };
          this.executions.update(current => [entry, ...current].slice(0, MAX_LOG_ENTRIES));
        });
      });

      this.connection.start()
        .then(() => this.zone.run(() => this.hubConnected.set(true)))
        .catch(() => this.zone.run(() => this.hubConnected.set(false)));
    });
  }

  private updateWorkflowRunningState(workflowId: string | number, isRunning: boolean): void {
    const targetId = String(workflowId);
    this.workflows.update((current) =>
      current.map(workflow =>
        String(workflow.id) === targetId
          ? { ...workflow, isRunning }
          : workflow
      )
    );
  }

  private findWorkflowById(workflowId: string | number | null | undefined): N8nWorkflow | undefined {
    if (workflowId === null || workflowId === undefined) {
      return undefined;
    }

    const id = String(workflowId);
    return this.workflows().find(workflow => String(workflow.id) === id);
  }

  private isWorkflowSelectable(workflowId: string | number | null | undefined): boolean {
    if (workflowId === null || workflowId === undefined) {
      return false;
    }

    const id = String(workflowId);
    return this.webhookWorkflows().some(workflow => String(workflow.id) === id);
  }
}
