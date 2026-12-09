import { Component, computed, inject, signal } from '@angular/core';
import { RouterLink, RouterLinkActive } from '@angular/router';
import { MatMenuModule } from '@angular/material/menu';
import { ChangeDetectionStrategy } from '@angular/core';
import { AppSwitcherComponent } from '../app-switcher/app-switcher.component';
import { FooterComponent } from '../footer/footer.component';
import { ProfileMenuComponent } from '../profile-menu/profile-menu.component';
import { MeService } from '../../../core/services/me.service';

interface NavItem {
  label: string;
  path?: string;
  icon: string;
  children?: NavItem[];
  target?: string;
  rightAlign?: boolean;
  /** Shown only to callers with one of these permissions (the API refuses the rest anyway). */
  permissions?: string[];
}

@Component({
  selector: 'app-navigation',
  imports: [
    RouterLink,
    RouterLinkActive,
    MatMenuModule,
    AppSwitcherComponent,
    FooterComponent,
    ProfileMenuComponent
  ],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <header class="bar">
      <app-switcher self="ghosts" />
      <a [routerLink]="'/'" class="brand">
        <span class="mark" aria-hidden="true"></span>
        GHOSTS
        @if (haunt()) {
          <span class="haunt" aria-hidden="true" (animationend)="gone($event)">
            <span class="wisp w1"></span><span class="wisp w2"></span>
            <svg class="ghost" viewBox="0 0 10 12">
              <path class="sheet" d="M1 11V5A4 4 0 0 1 9 5V11Q8 9.6 7 11Q6 9.6 5 11Q4 9.6 3 11Q2 9.6 1 11Z" />
              <g class="eyes"><ellipse cx="3.7" cy="5.4" rx=".75" ry=".95" /><ellipse cx="6.3" cy="5.4" rx=".75" ry=".95" /></g>
            </svg>
          </span>
        }
      </a>

      <nav class="tabs">
        @for (item of visibleItems(); track item.path || item.label) {
          @if (item.rightAlign) {
            <span class="spacer"></span>
          }
          @if (item.children && item.children.length > 0) {
            <div class="tab-group" routerLinkActive="active" [routerLinkActiveOptions]="{ exact: false }">
              <a class="tab" [routerLink]="item.path" routerLinkActive="active" [routerLinkActiveOptions]="{ exact: false }">
                <i class="fas {{item.icon}}"></i>
                <span>{{item.label}}</span>
              </a>
              <button type="button" class="tab caret" [matMenuTriggerFor]="menu" [attr.aria-label]="item.label + ' menu'">
                <i class="fas fa-chevron-down"></i>
              </button>
              <mat-menu #menu="matMenu">
                @for (child of item.children; track child.path) {
                  <a mat-menu-item [routerLink]="child.path" [target]="child.target || '_self'">
                    <i class="fas {{child.icon}}"></i>
                    <span>{{child.label}}</span>
                  </a>
                }
              </mat-menu>
            </div>
          } @else {
            <a class="tab" [routerLink]="item.path" routerLinkActive="active" [routerLinkActiveOptions]="{ exact: false }">
              <i class="fas {{item.icon}}"></i>
              <span>{{item.label}}</span>
            </a>
          }
        }
      </nav>

      <app-profile-menu />
    </header>

    <div class="main-content">
      <div class="content-wrapper">
        <ng-content></ng-content>
      </div>
      <app-footer></app-footer>
    </div>
  `,
  styles: [`
    :host {
      display: flex;
      flex-direction: column;
      min-height: 100vh;
    }

    .bar {
      display: flex;
      align-items: center;
      gap: 16px;
      height: 48px;
      padding: 0 16px;
      background: var(--gh-surface);
      border-bottom: 1px solid var(--gh-line);
    }

    .brand {
      display: flex;
      align-items: center;
      gap: 8px;
      font-weight: 600;
      color: var(--gh-ink) !important;
      text-decoration: none;
      white-space: nowrap;
    }

    .mark {
      width: 14px;
      height: 14px;
      border-radius: 4px;
      background: linear-gradient(135deg, var(--gh-brand-light) 0 50%, var(--gh-brand-dark) 50% 100%);
    }

    /* The other Ranger apps, in front of the name; closer to it than the bar's gap, as in Mission Control. */
    app-switcher {
      margin-right: -6px;
    }

    /* On the first load only: a small ghost after the name blinks, bobs, then drifts up and away, fading as it goes.
       Its place then closes, the margin cancelling the brand's gap, so the rest of the bar settles back without a jump. */
    .haunt {
      position: relative;
      flex: none;
      width: 10px;
      height: 12px;
      margin-left: -2px;
      pointer-events: none;
      animation: stow 0.3s 2.1s ease-in-out forwards;
    }

    .ghost {
      position: absolute;
      inset: 0;
      width: 10px;
      height: 12px;
      overflow: visible;
      filter: drop-shadow(0 0 2.5px var(--gh-brand-glow));
      animation: drift 1.7s 0.4s cubic-bezier(0.45, 0, 0.7, 0.6) both;
    }

    /* A pale sheet with a green edge on light; on dark the same sheet glows, as the mark's ghost does. */
    .sheet {
      fill: color-mix(in srgb, var(--gh-brand-light) 18%, #fff);
      stroke: var(--gh-brand);
      stroke-width: 1;
      stroke-linejoin: round;
      transform-box: fill-box;
      transform-origin: 50% 0;
      animation: sway 0.28s 0.7s ease-in-out 5 alternate both;
    }

    .eyes {
      fill: #0f3d24;
      transform-box: fill-box;
      transform-origin: 50% 50%;
      animation: blink 0.22s 0.45s ease-in-out both;
    }

    .wisp {
      position: absolute;
      bottom: 0;
      width: 3px;
      height: 3px;
      border-radius: 50%;
      background: color-mix(in srgb, var(--gh-brand) 45%, var(--gh-surface));
      opacity: 0;
      animation: wisp 0.9s 0.9s ease-out both;
    }

    .w1 { left: 1px; --dx: -3px; }
    .w2 { left: 5px; --dx: 1px; animation-delay: 1.05s; }

    @keyframes drift {
      0% { transform: translate(0, 0); opacity: 1; }
      12% { transform: translate(0, -1.5px); }
      24% { transform: translate(0, 0); }
      55% { opacity: 0.9; }
      100% { transform: translate(8px, -18px) scale(0.85); opacity: 0; }
    }
    @keyframes sway { from { transform: skewX(-7deg); } to { transform: skewX(7deg); } }
    @keyframes blink { 0%, 100% { transform: scaleY(1); } 50% { transform: scaleY(0.1); } }
    @keyframes wisp {
      0% { opacity: 0; transform: translate(0, 0) scale(0.4); }
      25% { opacity: 0.8; }
      100% { opacity: 0; transform: translate(var(--dx), 2px) scale(1.3); }
    }
    @keyframes stow { to { width: 0; margin-left: -8px; } }
    @media (prefers-reduced-motion: reduce) { .haunt { display: none; } }

    .tabs {
      display: flex;
      align-items: stretch;
      gap: 2px;
      flex: 1;
      height: 100%;
      overflow-x: auto;
      scrollbar-width: none; /* Firefox */
    }

    .tabs::-webkit-scrollbar {
      display: none; /* Chrome, Safari, Edge */
    }

    .spacer {
      flex: 1;
    }

    .tab-group {
      display: flex;
      align-items: stretch;
    }

    .tab {
      display: flex;
      align-items: center;
      gap: 6px;
      padding: 0 10px;
      border: 0;
      border-bottom: 2px solid transparent;
      background: none;
      font: 500 var(--gh-text) var(--gh-font);
      color: var(--gh-muted) !important;
      text-decoration: none;
      white-space: nowrap;
      cursor: pointer;
      transition: color 120ms, border-color 120ms;
    }

    .tab i {
      font-size: 12px;
    }

    .tab:hover {
      color: var(--gh-ink) !important;
    }

    .tab.active,
    .tab-group.active .caret {
      color: var(--gh-ink) !important;
      border-bottom-color: var(--gh-accent);
    }

    .tab-group .tab:first-child {
      padding-right: 4px;
    }

    .caret {
      padding: 0 8px 0 4px;
    }

    .caret i {
      font-size: 9px;
    }

    ::ng-deep .mat-mdc-menu-item i {
      margin-right: 12px;
      color: var(--gh-muted);
    }

    .main-content {
      display: flex;
      flex-direction: column;
      flex: 1;
    }

    .content-wrapper {
      flex: 1;
      padding: 20px;
    }

    @media (max-width: 1024px) {
      .tab span {
        display: none;
      }

      .tab i {
        font-size: 15px;
      }
    }
  `]
})
export class NavigationComponent {
  private readonly me = inject(MeService);

  /** The ghost after the name, until it has gone: once per page load, as the app has one bar and keeps it. */
  protected readonly haunt = signal(true);

  /** The ghost has gone and its place has closed (not a blink's, a wisp's or the drift's own end, which bubble up). */
  protected gone(event: AnimationEvent): void {
    if (event.target === event.currentTarget) this.haunt.set(false);
  }

  /** The tabs and menu entries the caller's permissions allow. */
  protected readonly visibleItems = computed(() => {
    const allowed = (item: NavItem) => !item.permissions || item.permissions.some(p => this.me.can(p));
    return this.navItems()
      .map(item => ({ ...item, children: item.children?.filter(allowed) }))
      .filter(item => allowed(item) || (item.children?.length ?? 0) > 0);
  });

  protected readonly navItems = signal<NavItem[]>([
    { label: 'Objectives', path: '/objectives', icon: 'fa-bullseye', permissions: ['ViewObjectives'] },
    { label: 'Scenarios', path: '/scenarios', icon: 'fa-file-alt' },
    { label: 'Executions', path: '/executions', icon: 'fa-play' },
    { label: 'Assessment', path: '/assessment', icon: 'fa-clipboard-check' },
    {
      label: 'NPCs',
      path: '/npcs',
      icon: 'fa-user',
      rightAlign: true,
      permissions: ['ViewNpcs'],
      children: [
        { label: 'Activities Overview', path: '/activities', icon: 'fa-list', permissions: ['ViewNpcs'] },
        { label: 'Live Network', path: '/activities/dynamic', icon: 'fa-project-diagram', target: '_blank', permissions: ['ViewNpcs'] },
        { label: 'Social', path: '/social', icon: 'fa-users', permissions: ['ViewNpcs'] }
      ]
    },
    {
      label: 'Timelines',
      path: '/timelines',
      icon: 'fa-stream',
      permissions: ['ViewTimelines', 'ViewSavedTimelines'],
      children: [
        { label: 'Machines', path: '/machines', icon: 'fa-desktop', permissions: ['ViewMachines'] },
        { label: 'Machine Groups', path: '/machine-groups', icon: 'fa-users-cog', permissions: ['ViewMachines'] }
      ]
    },
    { label: 'Workflows', path: '/n8n-workflows', icon: 'fa-project-diagram', permissions: ['ManageAnimations'] }
  ]);
}
