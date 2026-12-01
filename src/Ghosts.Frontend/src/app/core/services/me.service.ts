import { Injectable, computed, inject, signal } from '@angular/core';
import { HttpClient } from '@angular/common/http';
import { firstValueFrom } from 'rxjs';
import { ConfigService } from './config.service';

export type AuthMode = 'None' | 'Local' | 'Keycloak';

/** Who is at the keyboard, from GET /api/me. The server decides the mode; the browser only reads it. */
export interface Me {
  mode: AuthMode;
  signedIn: boolean;
  user: string | null;
  displayName: string | null;
  roles: string[];
  /** Filled in once permissions land; empty until then. */
  permissions: string[];
}

/** Read once before the app renders, beside ConfigService. */
@Injectable({ providedIn: 'root' })
export class MeService {
  private readonly http = inject(HttpClient);
  private readonly config = inject(ConfigService);
  readonly me = signal<Me | null>(null);
  readonly mode = computed<AuthMode>(() => this.me()?.mode ?? 'None');

  /** Whether the caller holds this app-wide permission. If the API couldn't say, the UI shows everything and the API decides. */
  can(permission: string): boolean {
    const me = this.me();
    return !me || me.permissions.includes(permission);
  }

  /** Where the browser goes to sign in with Keycloak, coming back to returnUrl. */
  signInUrl(returnUrl = location.pathname + location.search): string {
    return `${this.config.apiUrl}/auth/login?returnUrl=${encodeURIComponent(returnUrl)}`;
  }

  /**
   * Run by the app initializer. Keycloak mode without a session leaves for Keycloak and never settles, so nothing
   * renders on the way; Local mode without one starts on the sign-in form. If the API can't say, the app starts and
   * its pages say what's wrong.
   */
  async load(): Promise<void> {
    let me: Me;
    try {
      me = await firstValueFrom(this.http.get<Me>(`${this.config.apiUrl}/me`));
    } catch {
      this.me.set(null);
      return;
    }
    this.me.set(me);
    if (me.signedIn) return;
    if (me.mode === 'Keycloak') {
      location.assign(this.signInUrl());
      return new Promise<void>(() => {});
    }
    if (me.mode === 'Local' && location.pathname !== '/login') {
      // Before the router's first navigation, so it starts on the form
      history.replaceState(null, '', `/login?returnUrl=${encodeURIComponent(location.pathname + location.search)}`);
    }
  }

  async reload(): Promise<void> {
    this.me.set(await firstValueFrom(this.http.get<Me>(`${this.config.apiUrl}/me`)));
  }
}
