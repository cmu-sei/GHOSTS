import { Component, OnInit, inject, signal, computed } from '@angular/core';
import { CommonModule } from '@angular/common';
import { Router } from '@angular/router';
import { MatButtonModule } from '@angular/material/button';
import { MatCardModule } from '@angular/material/card';
import { MatProgressSpinnerModule } from '@angular/material/progress-spinner';
import { ChangeDetectionStrategy } from '@angular/core';
import { ScenarioService } from '../../../core/services';
import { Scenario } from '../../../core/models';
import { SearchBarComponent } from '../../../shared/components/search-bar/search-bar.component';

/**
 * The scenarios GHOSTS holds, read-only: scenarios are built in Mission Control. One made in GHOSTS before can still
 * be executed here; one from Mission Control is executed from Mission Control.
 */
@Component({
  selector: 'app-scenarios-list',
  standalone: true,
  imports: [
    CommonModule,
    MatButtonModule,
    MatCardModule,
    MatProgressSpinnerModule,
    SearchBarComponent
  ],
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './scenarios-list.component.html',
  styleUrls: ['./scenarios-list.component.scss']
})
export class ScenariosListComponent implements OnInit {
  private readonly scenarioService = inject(ScenarioService);
  private readonly router = inject(Router);

  protected readonly scenarios = signal<Scenario[]>([]);
  protected readonly loading = signal(true);
  protected readonly error = signal<string | null>(null);
  protected readonly searchTerm = signal('');

  protected readonly filteredScenarios = computed(() => {
    const search = this.searchTerm().toLowerCase().trim();
    if (!search) {
      return this.scenarios();
    }
    return this.scenarios().filter(scenario =>
      scenario.name?.toLowerCase().includes(search) ||
      scenario.description?.toLowerCase().includes(search)
    );
  });

  ngOnInit(): void {
    this.loadScenarios();
  }

  /** Whether the caller has this right on the scenario (an older API sends no rights: show everything). */
  protected has(scenario: Scenario, right: string): boolean {
    return !scenario.rights || scenario.rights.includes(right);
  }

  /** A scenario from Mission Control: its executions are created and controlled there. */
  protected fromMissionControl(scenario: Scenario): boolean {
    return !!scenario.chronicleId;
  }

  protected onSearchChange(searchTerm: string): void {
    this.searchTerm.set(searchTerm);
  }

  protected loadScenarios(): void {
    this.loading.set(true);
    this.error.set(null);

    this.scenarioService.getScenarios().subscribe({
      next: (scenarios) => {
        this.scenarios.set(scenarios);
        this.loading.set(false);
      },
      error: (error) => {
        console.error('Error loading scenarios', error);
        this.error.set('Failed to load scenarios. Make sure the API is running.');
        this.loading.set(false);
      }
    });
  }

  protected viewScenario(id: number): void {
    this.router.navigate(['/scenarios', id]);
  }

  protected executeScenario(scenario: Scenario, event: Event): void {
    event.stopPropagation();
    this.router.navigate(['/executions/new'], {
      queryParams: { scenarioId: scenario.id }
    });
  }

  protected formatDate(date: Date): string {
    return new Date(date).toLocaleDateString('en-US', {
      year: 'numeric',
      month: 'short',
      day: 'numeric',
      hour: '2-digit',
      minute: '2-digit'
    });
  }
}
