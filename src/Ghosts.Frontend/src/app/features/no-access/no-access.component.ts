import { ChangeDetectionStrategy, Component, inject } from '@angular/core';
import { RouterLink } from '@angular/router';
import { MatButtonModule } from '@angular/material/button';
import { MeService } from '../../core/services/me.service';

/** Where a link to a page the caller can't use lands. */
@Component({
  selector: 'app-no-access',
  imports: [RouterLink, MatButtonModule],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <section class="card">
      <h1>You don't have access</h1>
      <p>
        Your account ({{ me.me()?.user ?? 'unknown' }}) doesn't have a role that can use this page.
        Ask whoever runs GHOSTS if you need it.
      </p>
      <a mat-flat-button color="primary" routerLink="/">Go home</a>
    </section>
  `,
  styles: [`
    :host { display: flex; justify-content: center; padding-top: 10vh; }
    .card { max-width: 420px; padding: 24px; background: var(--gh-surface); border: 1px solid var(--gh-line); border-radius: 8px; }
    h1 { margin: 0 0 8px; font: 600 18px var(--gh-font); color: var(--gh-ink); }
    p { color: var(--gh-body); }
  `]
})
export class NoAccessComponent {
  protected readonly me = inject(MeService);
}
