import { ChangeDetectionStrategy, Component, OnInit, inject, signal } from '@angular/core';
import { HttpErrorResponse } from '@angular/common/http';
import { FormsModule } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MatCheckboxModule } from '@angular/material/checkbox';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatInputModule } from '@angular/material/input';
import { MatSelectModule } from '@angular/material/select';
import { APP_ROLES, LocalUser, UsersService } from '../../core/services/users.service';

/** Local mode's users page: Administrators add users, set roles, disable them and reset passwords. */
@Component({
  selector: 'app-users',
  imports: [FormsModule, MatButtonModule, MatCheckboxModule, MatFormFieldModule, MatInputModule, MatSelectModule],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <h1>Users</h1>
    @if (error()) { <p class="error" role="alert">{{ error() }}</p> }

    <table class="users">
      <thead><tr><th>Username</th><th>Name</th><th>Roles</th><th>Status</th><th>Last sign-in</th><th></th></tr></thead>
      <tbody>
        @for (user of users(); track user.username) {
          <tr [class.disabled]="user.disabled">
            <td>{{ user.username }}</td>
            <td>{{ user.displayName }}</td>
            <td>
              <mat-form-field appearance="outline" subscriptSizing="dynamic" class="roles">
                <mat-select multiple [ngModel]="user.roles" (ngModelChange)="setRoles(user, $event)" [attr.aria-label]="'Roles of ' + user.username">
                  @for (role of roles; track role) { <mat-option [value]="role">{{ role }}</mat-option> }
                </mat-select>
              </mat-form-field>
            </td>
            <td>{{ user.disabled ? 'Disabled' : user.lockedUntil && user.lockedUntil > now ? 'Locked out' : 'Active' }}</td>
            <td>{{ when(user.lastSignInAt) }}</td>
            <td class="actions">
              <button mat-button type="button" (click)="toggle(user)">{{ user.disabled ? 'Enable' : 'Disable' }}</button>
              <button mat-button type="button" (click)="reset(user)">Reset password</button>
            </td>
          </tr>
        }
      </tbody>
    </table>

    <h2>Add a user</h2>
    <form class="add" (ngSubmit)="add()" #form="ngForm">
      <mat-form-field appearance="outline"><mat-label>Username</mat-label>
        <input matInput name="username" required [(ngModel)]="draft.username" /></mat-form-field>
      <mat-form-field appearance="outline"><mat-label>Display name</mat-label>
        <input matInput name="displayName" [(ngModel)]="draft.displayName" /></mat-form-field>
      <mat-form-field appearance="outline"><mat-label>Password</mat-label>
        <input matInput type="password" name="password" autocomplete="new-password" required minlength="8" [(ngModel)]="draft.password" /></mat-form-field>
      <mat-form-field appearance="outline"><mat-label>Roles</mat-label>
        <mat-select multiple name="roles" [(ngModel)]="draft.roles">
          @for (role of roles; track role) { <mat-option [value]="role">{{ role }}</mat-option> }
        </mat-select></mat-form-field>
      <button mat-flat-button color="primary" type="submit" [disabled]="!form.valid">Add</button>
    </form>
  `,
  styles: [`
    h1 { margin: 0 0 16px; font: 600 20px var(--gh-font); color: var(--gh-ink); }
    h2 { margin: 24px 0 8px; font: 600 15px var(--gh-font); color: var(--gh-ink); }
    .users { width: 100%; border-collapse: collapse; background: var(--gh-surface); border: 1px solid var(--gh-line); }
    th, td { padding: 6px 10px; text-align: left; border-bottom: 1px solid var(--gh-line); font-size: var(--gh-text); }
    th { color: var(--gh-muted); font-weight: 500; }
    tr.disabled td { color: var(--gh-faint); }
    .roles { width: 260px; }
    .actions { white-space: nowrap; }
    .add { display: flex; flex-wrap: wrap; gap: 8px; align-items: baseline; }
    .error { color: var(--gh-bad); }
  `]
})
export class UsersComponent implements OnInit {
  private readonly service = inject(UsersService);
  protected readonly roles = APP_ROLES;
  protected readonly users = signal<LocalUser[]>([]);
  protected readonly error = signal<string | null>(null);
  protected readonly now = new Date().toISOString();
  protected draft = { username: '', displayName: '', password: '', roles: [] as string[] };

  ngOnInit(): void {
    this.load();
  }

  protected add(): void {
    this.service.add(this.draft).subscribe({
      next: () => { this.draft = { username: '', displayName: '', password: '', roles: [] }; this.load(); },
      error: e => this.fail(e)
    });
  }

  protected setRoles(user: LocalUser, roles: string[]): void {
    this.service.update(user.username, { roles }).subscribe({ next: () => this.load(), error: e => { this.fail(e); this.load(); } });
  }

  protected toggle(user: LocalUser): void {
    this.service.update(user.username, { disabled: !user.disabled }).subscribe({ next: () => this.load(), error: e => this.fail(e) });
  }

  protected reset(user: LocalUser): void {
    const password = prompt(`A new password for ${user.username} (at least 8 characters):`);
    if (!password) return;
    this.service.resetPassword(user.username, password).subscribe({ next: () => this.load(), error: e => this.fail(e) });
  }

  protected when(at: string | null): string {
    return at ? at.slice(0, 16).replace('T', ' ') : 'Never';
  }

  private load(): void {
    this.error.set(null);
    this.service.list().subscribe({ next: users => this.users.set(users), error: e => this.fail(e) });
  }

  private fail(e: unknown): void {
    this.error.set(e instanceof HttpErrorResponse && e.error?.error ? e.error.error : "That didn't work. Try again.");
  }
}
