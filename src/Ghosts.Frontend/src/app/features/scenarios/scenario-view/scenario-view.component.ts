import { ChangeDetectionStrategy, Component, OnInit, computed, inject, signal } from '@angular/core';
import { CommonModule } from '@angular/common';
import { ActivatedRoute, Router } from '@angular/router';
import { MatButtonModule } from '@angular/material/button';
import { MatProgressSpinnerModule } from '@angular/material/progress-spinner';
import { MatTabsModule } from '@angular/material/tabs';
import { ScenarioService } from '../../../core/services';
import { Scenario } from '../../../core/models';
import { ScenarioMembersComponent } from '../scenario-members/scenario-members.component';

/**
 * One scenario, read-only. Scenarios are built in Mission Control; this shows what GHOSTS holds of one, lets its Owners
 * manage its members, and executes one that was made in GHOSTS before.
 */
@Component({
  selector: 'app-scenario-view',
  standalone: true,
  imports: [CommonModule, MatButtonModule, MatProgressSpinnerModule, MatTabsModule, ScenarioMembersComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './scenario-view.component.html',
  styleUrls: ['./scenario-view.component.scss']
})
export class ScenarioViewComponent implements OnInit {
  private readonly scenarioService = inject(ScenarioService);
  private readonly route = inject(ActivatedRoute);
  private readonly router = inject(Router);

  protected readonly scenario = signal<Scenario | null>(null);
  protected readonly loading = signal(true);
  protected readonly error = signal<string | null>(null);

  protected readonly fromMissionControl = computed(() => !!this.scenario()?.chronicleId);
  protected readonly canRun = computed(() => {
    const s = this.scenario();
    return !!s && !s.chronicleId && !!s.publishedAt && (!s.rights || s.rights.includes('run'));
  });
  protected readonly canManage = computed(() => {
    const rights = this.scenario()?.rights;
    return !rights || rights.includes('manage');
  });
  protected readonly events = computed(() => this.scenario()?.timeline?.events ?? []);

  ngOnInit(): void {
    const id = +this.route.snapshot.params['id'];
    this.scenarioService.getScenario(id).subscribe({
      next: (scenario) => {
        this.scenario.set(scenario);
        this.loading.set(false);
      },
      error: () => {
        this.error.set('This scenario could not be loaded.');
        this.loading.set(false);
      }
    });
  }

  protected backToList(): void {
    this.router.navigate(['/scenarios']);
  }

  protected execute(): void {
    this.router.navigate(['/executions/new'], { queryParams: { scenarioId: this.scenario()!.id } });
  }
}
