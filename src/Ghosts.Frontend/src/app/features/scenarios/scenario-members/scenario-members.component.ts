import { ChangeDetectionStrategy, Component, OnInit, inject, input, signal } from '@angular/core';
import { HttpErrorResponse } from '@angular/common/http';
import { FormsModule } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatInputModule } from '@angular/material/input';
import { MatSelectModule } from '@angular/material/select';
import { MEMBERSHIP_ROLES, ScenarioMember } from '../../../core/models/scenario.model';
import { ScenarioService } from '../../../core/services/scenario.service';

/** The scenario's members, for its Owners: add a username with a role, change a role, remove someone. */
@Component({
  selector: 'app-scenario-members',
  imports: [FormsModule, MatButtonModule, MatFormFieldModule, MatInputModule, MatSelectModule],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <section class="members">
      <h3>Members</h3>
      <p class="hint">Owners manage members and publish. Editors change the scenario. Deployers run it. Participants take part.</p>
      @if (error()) { <p class="error" role="alert">{{ error() }}</p> }
      <ul>
        @for (member of members(); track member.username) {
          <li>
            <span class="name">{{ member.username }}</span>
            <mat-form-field appearance="outline" subscriptSizing="dynamic">
              <mat-select [ngModel]="member.role" (ngModelChange)="put(member.username, $event)" [attr.aria-label]="'Role of ' + member.username">
                @for (role of roles; track role) { <mat-option [value]="role">{{ role }}</mat-option> }
              </mat-select>
            </mat-form-field>
            <button mat-button color="warn" type="button" (click)="remove(member.username)">Remove</button>
          </li>
        }
      </ul>
      <form (ngSubmit)="add()" class="add">
        <mat-form-field appearance="outline" subscriptSizing="dynamic"><mat-label>Username</mat-label>
          <input matInput name="username" [(ngModel)]="username" /></mat-form-field>
        <mat-form-field appearance="outline" subscriptSizing="dynamic"><mat-label>Role</mat-label>
          <mat-select name="role" [(ngModel)]="role">
            @for (r of roles; track r) { <mat-option [value]="r">{{ r }}</mat-option> }
          </mat-select></mat-form-field>
        <button mat-stroked-button type="submit" [disabled]="!username.trim()">Add member</button>
      </form>
    </section>
  `,
  styles: [`
    .members { margin: 16px 0; padding: 16px; background: var(--gh-surface); border: 1px solid var(--gh-line); border-radius: 8px; }
    h3 { margin: 0 0 4px; font: 600 14px var(--gh-font); color: var(--gh-ink); }
    .hint { margin: 0 0 12px; color: var(--gh-muted); font-size: var(--gh-small); }
    ul { list-style: none; margin: 0 0 12px; padding: 0; }
    li { display: flex; align-items: center; gap: 12px; padding: 4px 0; }
    .name { min-width: 160px; }
    .add { display: flex; gap: 8px; align-items: center; }
    .error { color: var(--gh-bad); }
  `]
})
export class ScenarioMembersComponent implements OnInit {
  readonly scenarioId = input.required<number>();
  private readonly service = inject(ScenarioService);
  protected readonly roles = MEMBERSHIP_ROLES;
  protected readonly members = signal<ScenarioMember[]>([]);
  protected readonly error = signal<string | null>(null);
  protected username = '';
  protected role = 'Editor';

  ngOnInit(): void {
    this.load();
  }

  protected add(): void {
    this.put(this.username.trim(), this.role);
    this.username = '';
  }

  protected put(username: string, role: string): void {
    this.service.putMember(this.scenarioId(), username, role).subscribe({ next: () => this.load(), error: e => { this.fail(e); this.load(); } });
  }

  protected remove(username: string): void {
    this.service.removeMember(this.scenarioId(), username).subscribe({ next: () => this.load(), error: e => this.fail(e) });
  }

  private load(): void {
    this.error.set(null);
    this.service.getMembers(this.scenarioId()).subscribe({ next: m => this.members.set(m), error: e => this.fail(e) });
  }

  private fail(e: unknown): void {
    this.error.set(e instanceof HttpErrorResponse && e.error?.error ? e.error.error : "That didn't work. Try again.");
  }
}
