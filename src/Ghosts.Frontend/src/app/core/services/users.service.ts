import { Injectable, inject } from '@angular/core';
import { HttpClient } from '@angular/common/http';
import { Observable } from 'rxjs';
import { ConfigService } from './config.service';

/** A user of GHOSTS's own sign-in (Local mode). */
export interface LocalUser {
  username: string;
  displayName: string;
  roles: string[];
  disabled: boolean;
  lockedUntil: string | null;
  createdAt: string;
  lastSignInAt: string | null;
}

export const APP_ROLES = ['Administrator', 'Content Developer', 'Range Operator', 'Integration'];

/** The users page's calls (api/users, Administrators in Local mode). */
@Injectable({ providedIn: 'root' })
export class UsersService {
  private readonly http = inject(HttpClient);
  private readonly config = inject(ConfigService);
  private get url(): string { return `${this.config.apiUrl}/users`; }

  list(): Observable<LocalUser[]> {
    return this.http.get<LocalUser[]>(this.url);
  }

  add(user: { username: string; displayName: string; password: string; roles: string[] }): Observable<LocalUser> {
    return this.http.post<LocalUser>(this.url, user);
  }

  update(username: string, change: { displayName?: string; roles?: string[]; disabled?: boolean }): Observable<LocalUser> {
    return this.http.put<LocalUser>(`${this.url}/${encodeURIComponent(username)}`, change);
  }

  resetPassword(username: string, password: string): Observable<void> {
    return this.http.post<void>(`${this.url}/${encodeURIComponent(username)}/password`, { password });
  }
}
