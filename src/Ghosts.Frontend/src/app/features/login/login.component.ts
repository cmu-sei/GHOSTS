import { ChangeDetectionStrategy, Component, inject, signal } from '@angular/core';
import { HttpClient, HttpErrorResponse } from '@angular/common/http';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute } from '@angular/router';
import { MatButtonModule } from '@angular/material/button';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatInputModule } from '@angular/material/input';
import { firstValueFrom } from 'rxjs';
import { ConfigService } from '../../core/services/config.service';
import { MeService } from '../../core/services/me.service';
import { appAddress } from '../../core/services/address';

/** A path on this site to go back to, or home: never somewhere else. */
export function localPath(url: string | null): string {
  return url && url.startsWith('/') && !url.startsWith('//') && !url.startsWith('/\\') ? url : '/';
}

/** Local mode's sign-in form. Keycloak mode never shows it; Keycloak has its own page. */
@Component({
  selector: 'app-login',
  imports: [FormsModule, MatFormFieldModule, MatInputModule, MatButtonModule],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <section class="card">
      <h1>Sign in to GHOSTS</h1>
      @if (me.mode() !== 'Local') {
        <p class="note">Sign-in with a GHOSTS password is off on this server.</p>
      } @else {
        <form (ngSubmit)="submit()" #form="ngForm">
          <mat-form-field appearance="outline">
            <mat-label>Username</mat-label>
            <input matInput name="username" autocomplete="username" required [(ngModel)]="username" />
          </mat-form-field>
          <mat-form-field appearance="outline">
            <mat-label>Password</mat-label>
            <input matInput type="password" name="password" autocomplete="current-password" required [(ngModel)]="password" />
          </mat-form-field>
          @if (error()) {
            <p class="error" role="alert">{{ error() }}</p>
          }
          <button mat-flat-button color="primary" type="submit" [disabled]="busy() || !form.valid">Sign in</button>
        </form>
      }
    </section>
  `,
  styles: [`
    :host { display: flex; justify-content: center; padding-top: 10vh; }
    .card {
      width: 100%; max-width: 360px; padding: 24px;
      background: var(--gh-surface); border: 1px solid var(--gh-line); border-radius: 8px;
    }
    h1 { margin: 0 0 16px; font: 600 18px var(--gh-font); color: var(--gh-ink); }
    form { display: flex; flex-direction: column; gap: 4px; }
    .error { margin: 0 0 12px; color: var(--gh-bad); font-size: var(--gh-small); }
    .note { color: var(--gh-muted); }
  `]
})
export class LoginComponent {
  protected readonly me = inject(MeService);
  private readonly http = inject(HttpClient);
  private readonly config = inject(ConfigService);
  private readonly route = inject(ActivatedRoute);

  protected username = '';
  protected password = '';
  protected readonly busy = signal(false);
  protected readonly error = signal<string | null>(null);

  async submit(): Promise<void> {
    this.busy.set(true);
    this.error.set(null);
    try {
      await firstValueFrom(this.http.post(`${this.config.apiUrl}/auth/login`, { username: this.username, password: this.password }));
      // A fresh start, so every page loads as the signed-in user
      location.assign(appAddress(localPath(this.route.snapshot.queryParamMap.get('returnUrl'))));
    } catch (e) {
      this.error.set(e instanceof HttpErrorResponse && e.status === 401
        ? "That username and password don't match a user who can sign in."
        : 'Signing in failed. Try again.');
      this.busy.set(false);
    }
  }
}
