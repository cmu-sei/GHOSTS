import { ChangeDetectionStrategy, Component, computed, inject } from '@angular/core';
import { MatDialog } from '@angular/material/dialog';
import { MatMenuModule } from '@angular/material/menu';
import { RouterLink } from '@angular/router';
import { ConfigService } from '../../../core/services/config.service';
import { HelpService } from '../../../core/services/help.service';
import { MeService } from '../../../core/services/me.service';
import { ThemeService } from '../../../core/services/theme.service';
import { ChangePasswordDialogComponent } from './change-password-dialog.component';

/**
 * The person's pill in the top bar: an initial and their name, opening on who they are and their roles, the Guide,
 * light or dark mode, Sign out and, in Local mode, Change password. In None mode it says sign-in is off: everyone is an administrator.
 */
@Component({
  selector: 'app-profile-menu',
  imports: [MatMenuModule, RouterLink],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <button #pill type="button" class="pill" [matMenuTriggerFor]="menu" [attr.aria-label]="label()" [title]="label()">
      <span class="avatar" aria-hidden="true">{{ initial() }}</span>
      @if (user()) { <span class="name">{{ user() }}</span> }
      <i class="fas fa-chevron-down" aria-hidden="true"></i>
    </button>
    <mat-menu #menu="matMenu" xPosition="before">
      <div class="who" (click)="$event.stopPropagation()" role="presentation">
        @if (mode() === 'None') {
          <strong>Sign-in is off</strong>
          <span>Everyone is an administrator{{ user() ? ' (' + user() + ')' : '' }}.</span>
        } @else if (signedIn()) {
          <span>Signed in as <strong>{{ displayName() }}</strong></span>
          @if (displayName() !== user()) { <span class="muted">{{ user() }}</span> }
          <span class="muted">{{ roles() || 'No roles' }}</span>
        } @else {
          <span>Not signed in</span>
        }
      </div>
      <button mat-menu-item type="button" class="guide-item" (click)="help.show('page', null, pill)">
        <i class="fas fa-circle-question"></i><span>Guide</span>
      </button>
      <button mat-menu-item type="button" (click)="theme.toggle()">
        @if (theme.theme() === 'dark') {
          <i class="fas fa-sun"></i><span>Light mode</span>
        } @else {
          <i class="fas fa-moon"></i><span>Dark mode</span>
        }
      </button>
      @if (mode() === 'Local' && signedIn() && canManageUsers()) {
        <a mat-menu-item routerLink="/users">
          <i class="fas fa-users-cog"></i><span>Users</span>
        </a>
      }
      @if (mode() === 'Local' && signedIn()) {
        <button mat-menu-item type="button" (click)="changePassword()">
          <i class="fas fa-key"></i><span>Change password</span>
        </button>
      }
      @if (mode() !== 'None' && signedIn()) {
        <form method="post" [attr.action]="logoutUrl()">
          <button mat-menu-item type="submit">
            <i class="fas fa-sign-out-alt"></i><span>Sign out</span>
          </button>
        </form>
      }
    </mat-menu>
  `,
  styles: [`
    :host { display: flex; align-items: center; flex: none; }
    .pill {
      display: flex; align-items: center; gap: 6px; height: 28px; padding: 0 8px 0 3px;
      border: 1px solid var(--gh-line); border-radius: 999px; background: var(--gh-surface);
      font: 500 var(--gh-small) var(--gh-font); color: var(--gh-muted); cursor: pointer;
      transition: border-color 120ms, color 120ms, background 120ms;
    }
    .pill:hover, .pill[aria-expanded='true'] { border-color: var(--gh-accent); color: var(--gh-accent); background: var(--gh-accent-soft); }
    .pill i { font-size: 9px; }
    .avatar {
      display: grid; place-items: center; width: 20px; height: 20px; border-radius: 50%;
      background: var(--gh-accent); color: var(--gh-on-accent); font: 600 11px/1 var(--gh-font); text-transform: uppercase;
    }
    .name { max-width: 16ch; overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }
    .who {
      display: flex; flex-direction: column; gap: 2px; padding: 8px 16px 10px; border-bottom: 1px solid var(--gh-line);
      font-size: var(--gh-small); color: var(--gh-body); max-width: 260px;
    }
    .who strong { color: var(--gh-ink); font-weight: 600; }
    .muted { color: var(--gh-muted); }
    form { margin: 0; }
  `]
})
export class ProfileMenuComponent {
  private readonly meService = inject(MeService);
  private readonly me = this.meService.me;
  private readonly config = inject(ConfigService);
  private readonly dialog = inject(MatDialog);
  protected readonly theme = inject(ThemeService);
  protected readonly help = inject(HelpService);

  protected readonly mode = computed(() => this.me()?.mode ?? 'None');
  protected readonly signedIn = computed(() => !!this.me()?.signedIn);
  protected readonly user = computed(() => this.me()?.user ?? null);
  protected readonly displayName = computed(() => this.me()?.displayName ?? this.user());
  protected readonly roles = computed(() => (this.me()?.roles ?? []).join(', '));
  protected readonly initial = computed(() => this.user()?.trim()[0] ?? '?');
  protected readonly label = computed(() => (this.user() ? `Account: ${this.user()}` : 'Account'));
  protected readonly canManageUsers = computed(() => this.meService.can('ManageUsers'));
  protected readonly logoutUrl = computed(() => `${this.config.apiUrl}/auth/logout`);

  protected changePassword(): void {
    this.dialog.open(ChangePasswordDialogComponent);
  }
}
