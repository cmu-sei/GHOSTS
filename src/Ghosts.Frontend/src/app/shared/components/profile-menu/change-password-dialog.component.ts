import { ChangeDetectionStrategy, Component, inject, signal } from '@angular/core';
import { HttpClient, HttpErrorResponse } from '@angular/common/http';
import { FormsModule } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MatDialogModule, MatDialogRef } from '@angular/material/dialog';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatInputModule } from '@angular/material/input';
import { firstValueFrom } from 'rxjs';
import { ConfigService } from '../../../core/services/config.service';

/** Local mode: the signed-in user changes their own password. */
@Component({
  selector: 'app-change-password-dialog',
  imports: [FormsModule, MatDialogModule, MatFormFieldModule, MatInputModule, MatButtonModule],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <h2 mat-dialog-title>Change password</h2>
    <form (ngSubmit)="submit()" #form="ngForm">
      <mat-dialog-content class="fields">
        <mat-form-field appearance="outline">
          <mat-label>Current password</mat-label>
          <input matInput type="password" name="current" autocomplete="current-password" required [(ngModel)]="current" />
        </mat-form-field>
        <mat-form-field appearance="outline">
          <mat-label>New password</mat-label>
          <input matInput type="password" name="replacement" autocomplete="new-password" required minlength="8" [(ngModel)]="replacement" />
          <mat-hint>At least 8 characters</mat-hint>
        </mat-form-field>
        @if (error()) {
          <p class="error" role="alert">{{ error() }}</p>
        }
      </mat-dialog-content>
      <mat-dialog-actions align="end">
        <button mat-button type="button" mat-dialog-close>Cancel</button>
        <button mat-flat-button color="primary" type="submit" [disabled]="busy() || !form.valid">Change</button>
      </mat-dialog-actions>
    </form>
  `,
  styles: [`
    .fields { display: flex; flex-direction: column; gap: 8px; min-width: 300px; }
    .error { margin: 0; color: var(--gh-bad); font-size: var(--gh-small); }
  `]
})
export class ChangePasswordDialogComponent {
  private readonly http = inject(HttpClient);
  private readonly config = inject(ConfigService);
  private readonly ref = inject(MatDialogRef<ChangePasswordDialogComponent>);

  protected current = '';
  protected replacement = '';
  protected readonly busy = signal(false);
  protected readonly error = signal<string | null>(null);

  async submit(): Promise<void> {
    this.busy.set(true);
    this.error.set(null);
    try {
      await firstValueFrom(this.http.post(`${this.config.apiUrl}/auth/password`,
        { currentPassword: this.current, newPassword: this.replacement }));
      this.ref.close(true);
    } catch (e) {
      const detail = e instanceof HttpErrorResponse ? e.error?.detail : null;
      this.error.set(detail ?? 'Changing the password failed. Try again.');
      this.busy.set(false);
    }
  }
}
