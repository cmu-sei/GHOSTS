import { Injectable, inject } from '@angular/core';
import { HttpClient } from '@angular/common/http';
import { Observable } from 'rxjs';
import { Scenario, ScenarioMember } from '../models/scenario.model';
import { ConfigService } from './config.service';

/** The scenarios GHOSTS holds. They are built in Mission Control; here they are listed and run. */
@Injectable({
  providedIn: 'root'
})
export class ScenarioService {
  private readonly http = inject(HttpClient);
  private readonly config = inject(ConfigService);

  private get apiUrl(): string {
    return `${this.config.apiUrl}/scenarios`;
  }

  getScenarios(): Observable<Scenario[]> {
    return this.http.get<Scenario[]>(this.apiUrl);
  }

  getScenario(id: number): Observable<Scenario> {
    return this.http.get<Scenario>(`${this.apiUrl}/${id}`);
  }

  getMembers(id: number): Observable<ScenarioMember[]> {
    return this.http.get<ScenarioMember[]>(`${this.apiUrl}/${id}/members`);
  }

  putMember(id: number, username: string, role: string): Observable<ScenarioMember> {
    return this.http.put<ScenarioMember>(`${this.apiUrl}/${id}/members/${encodeURIComponent(username)}`, { username, role });
  }

  removeMember(id: number, username: string): Observable<void> {
    return this.http.delete<void>(`${this.apiUrl}/${id}/members/${encodeURIComponent(username)}`);
  }
}
