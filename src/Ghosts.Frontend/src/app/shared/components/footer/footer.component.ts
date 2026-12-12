import { Component, computed, inject, OnInit, signal } from '@angular/core';
import { HttpClient } from '@angular/common/http';
import { ChangeDetectionStrategy } from '@angular/core';
import { StatusService, ConfigService } from '../../../core/services';
import { ApiStatus } from '../../../core/models';

@Component({
  selector: 'app-footer',
  imports: [],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <footer class="footer">
      <span class="notice">
        @if (status()) {
          GHOSTS v{{ status()?.version }} ({{ status()?.versionFile }} on dotnet {{ status()?.versionEnvironment }}){{ builds() }}.
        } @else {
          GHOSTS{{ builds() }}.
        }
      </span>
      <span class="notice links">
        <a [href]="swaggerUrl()" target="_blank">API Swagger</a>
        <a [href]="grafanaUrl()" target="_blank">Grafana</a>
        <a href="https://cmu-sei.github.io/GHOSTS/" target="_blank">Docs</a>
        <a class="repo" href="https://github.com/cmu-sei/GHOSTS" target="_blank" rel="noopener"
           aria-label="GHOSTS on GitHub" title="GHOSTS on GitHub"><svg viewBox="0 0 16 16" aria-hidden="true"><path fill="currentColor" d="M8 0C3.58 0 0 3.58 0 8c0 3.54 2.29 6.53 5.47 7.59.4.07.55-.17.55-.38 0-.19-.01-.82-.01-1.49-2.01.37-2.53-.49-2.69-.94-.09-.23-.48-.94-.82-1.13-.28-.15-.68-.52-.01-.53.63-.01 1.08.58 1.23.82.72 1.21 1.87.87 2.33.66.07-.52.28-.87.51-1.07-1.78-.2-3.64-.89-3.64-3.95 0-.87.31-1.59.82-2.15-.08-.2-.36-1.02.08-2.12 0 0 .67-.21 2.2.82.64-.18 1.32-.27 2-.27.68 0 1.36.09 2 .27 1.53-1.04 2.2-.82 2.2-.82.44 1.1.16 1.92.08 2.12.51.56.82 1.27.82 2.15 0 3.07-1.87 3.75-3.65 3.95.29.25.54.73.54 1.48 0 1.07-.01 1.93-.01 2.2 0 .21.15.46.55.38A8.013 8.013 0 0016 8c0-4.42-3.58-8-8-8z"/></svg></a>
        CERT © 2017. All rights reserved.
      </span>
    </footer>
  `,
  styles: [`
    :host { display: block; flex: none; }
    .footer {
      display: flex; align-items: center; justify-content: space-between; gap: 16px;
      min-height: 24px; padding: 0 16px;
      border-top: 1px solid var(--gh-line); background: var(--gh-surface);
      font-size: 11px; color: var(--gh-faint);
    }
    .notice { overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }
    .links { display: flex; align-items: center; gap: 12px; }
    .links a { color: var(--gh-faint); text-decoration: none; }
    .links a:hover { color: var(--gh-ink); }
    .repo { display: inline-flex; }
    .repo svg { width: 12px; height: 12px; }
  `]
})
export class FooterComponent implements OnInit {
  private readonly statusService = inject(StatusService);
  private readonly configService = inject(ConfigService);

  private readonly http = inject(HttpClient);

  protected readonly status = signal<ApiStatus | null>(null);
  /** The commit this UI's image was built from (build.json, beside index.html); null until known, or when there is none. */
  protected readonly uiCommit = signal<string | null>(null);
  /** " · api ae35905 · ui 1a2b3c4", with whichever commits are known. */
  protected readonly builds = computed(() =>
    [this.status()?.commit ? `api ${this.status()?.commit}` : null, this.uiCommit() ? `ui ${this.uiCommit()}` : null]
      .filter(Boolean).map(part => ` · ${part}`).join(''));
  protected readonly grafanaUrl = signal<string>('');
  protected readonly swaggerUrl = signal<string>('');

  ngOnInit(): void {
    this.loadStatus();
    this.loadUiCommit();
    this.constructGrafanaUrl();
    this.constructSwaggerUrl();
  }

  private loadStatus(): void {
    this.statusService.getStatus().subscribe({
      next: (status) => {
        this.status.set(status);
      },
      error: () => {
        // Silently fail - footer will display without version info
      }
    });
  }

  private loadUiCommit(): void {
    // Relative to <base href>, so it is found under a path too. Without a build.json the answer isn't JSON: an error.
    this.http.get<{ commit?: string }>('build.json').subscribe({
      next: (build) => this.uiCommit.set(typeof build?.commit === 'string' && build.commit ? build.commit : null),
      error: () => this.uiCommit.set(null)
    });
  }

  private constructGrafanaUrl(): void {
    // Construct Grafana URL based on current host
    const protocol = window.location.protocol;
    const hostname = window.location.hostname;
    const grafanaUrl = `${protocol}//${hostname}:3000`;
    this.grafanaUrl.set(grafanaUrl);
  }

  private constructSwaggerUrl(): void {
    // Construct Swagger URL based on API URL
    this.swaggerUrl.set(`${this.configService.apiRootUrl}swagger/`);
  }
}
