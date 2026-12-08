import { Injectable, inject } from '@angular/core';
import { HttpClient, HttpParams } from '@angular/common/http';
import { Observable } from 'rxjs';
import { ConfigService } from './config.service';
import {
  Execution,
  ExecutionSummary,
  ExecutionEvent,
  ExecutionMetricSnapshot,
  ExecutionTimelineItem,
  CreateExecutionRequest,
  UpdateExecutionRequest,
  CreateExecutionEventRequest,
  CompleteTimelineItemRequest,
  ExecutionState,
  SetFlagsRequest,
  RecordDecisionRequest,
  MarkResponseRequest,
  NpcBinding,
  BindingResult,
  ExecutionTerrain,
  TerrainMapLayer,
  ExecutionChronicle,
} from '../models/execution.model';

@Injectable({
  providedIn: 'root',
})
export class ExecutionService {
  private readonly http = inject(HttpClient);
  private readonly configService = inject(ConfigService);

  private get apiUrl(): string {
    return `${this.configService.apiUrl}/executions`;
  }

  // Get all executions or filter by scenario
  getExecutions(scenarioId?: number): Observable<ExecutionSummary[]> {
    let params = new HttpParams();
    if (scenarioId !== undefined) {
      params = params.set('scenarioId', scenarioId.toString());
    }
    return this.http.get<ExecutionSummary[]>(this.apiUrl, { params });
  }

  // Get single execution by ID
  getExecution(id: number): Observable<Execution> {
    return this.http.get<Execution>(`${this.apiUrl}/${id}`);
  }

  // Get execution events
  getExecutionEvents(
    id: number,
    eventType?: string,
    limit?: number
  ): Observable<ExecutionEvent[]> {
    let params = new HttpParams();
    if (eventType) {
      params = params.set('eventType', eventType);
    }
    if (limit !== undefined) {
      params = params.set('limit', limit.toString());
    }
    return this.http.get<ExecutionEvent[]>(`${this.apiUrl}/${id}/events`, {
      params,
    });
  }

  // Get execution metric snapshots
  getExecutionMetrics(
    id: number,
    limit?: number
  ): Observable<ExecutionMetricSnapshot[]> {
    let params = new HttpParams();
    if (limit !== undefined) {
      params = params.set('limit', limit.toString());
    }
    return this.http.get<ExecutionMetricSnapshot[]>(
      `${this.apiUrl}/${id}/metrics`,
      { params }
    );
  }

  // Create new execution
  createExecution(
    request: CreateExecutionRequest
  ): Observable<Execution> {
    return this.http.post<Execution>(this.apiUrl, request);
  }

  // Update execution
  updateExecution(
    id: number,
    request: UpdateExecutionRequest
  ): Observable<void> {
    return this.http.put<void>(`${this.apiUrl}/${id}`, request);
  }

  // Delete execution
  deleteExecution(id: number): Observable<void> {
    return this.http.delete<void>(`${this.apiUrl}/${id}`);
  }

  // Lifecycle operations
  startExecution(id: number): Observable<Execution> {
    return this.http.post<Execution>(`${this.apiUrl}/${id}/start`, {});
  }

  pauseExecution(id: number): Observable<Execution> {
    return this.http.post<Execution>(`${this.apiUrl}/${id}/pause`, {});
  }

  stopExecution(id: number, failed = false): Observable<Execution> {
    return this.http.post<Execution>(`${this.apiUrl}/${id}/stop`, null, {
      params: { failed: failed.toString() },
    });
  }

  cancelExecution(id: number): Observable<Execution> {
    return this.http.post<Execution>(`${this.apiUrl}/${id}/cancel`, {});
  }

  // Add event to execution
  addExecutionEvent(
    id: number,
    request: CreateExecutionEventRequest
  ): Observable<ExecutionEvent> {
    return this.http.post<ExecutionEvent>(
      `${this.apiUrl}/${id}/events`,
      request
    );
  }

  // Add metric snapshot
  addMetricSnapshot(id: number, metrics: any): Observable<ExecutionMetricSnapshot> {
    return this.http.post<ExecutionMetricSnapshot>(
      `${this.apiUrl}/${id}/metrics`,
      metrics
    );
  }

  // Update current execution metrics
  updateExecutionMetrics(id: number, metrics: any): Observable<void> {
    return this.http.put<void>(`${this.apiUrl}/${id}/metrics`, metrics);
  }

  // Set execution error
  setExecutionError(id: number, error: any): Observable<void> {
    return this.http.put<void>(`${this.apiUrl}/${id}/error`, error);
  }

  /** Where an execution from Mission Control came from, and how each of its planned events maps in GHOSTS. */
  getChronicle(executionId: number): Observable<ExecutionChronicle> {
    return this.http.get<ExecutionChronicle>(`${this.apiUrl}/${executionId}/chronicle`);
  }

  // Timeline items
  getTimelineItems(executionId: number): Observable<ExecutionTimelineItem[]> {
    return this.http.get<ExecutionTimelineItem[]>(
      `${this.apiUrl}/${executionId}/timeline-items`
    );
  }

  completeTimelineItem(
    executionId: number,
    itemId: number,
    request: CompleteTimelineItemRequest
  ): Observable<ExecutionTimelineItem> {
    return this.http.post<ExecutionTimelineItem>(
      `${this.apiUrl}/${executionId}/timeline-items/${itemId}/complete`,
      request
    );
  }

  // Run state
  getState(executionId: number): Observable<ExecutionState> {
    return this.http.get<ExecutionState>(`${this.apiUrl}/${executionId}/state`);
  }

  setFlags(executionId: number, request: SetFlagsRequest): Observable<ExecutionState> {
    return this.http.post<ExecutionState>(`${this.apiUrl}/${executionId}/state/flags`, request);
  }

  recordDecision(
    executionId: number,
    itemId: number,
    request: RecordDecisionRequest
  ): Observable<ExecutionState> {
    return this.http.post<ExecutionState>(
      `${this.apiUrl}/${executionId}/timeline-items/${itemId}/decision`,
      request
    );
  }

  markResponse(
    executionId: number,
    itemId: number,
    request: MarkResponseRequest
  ): Observable<ExecutionState> {
    return this.http.post<ExecutionState>(
      `${this.apiUrl}/${executionId}/timeline-items/${itemId}/response`,
      request
    );
  }

  // NPC bindings
  getNpcBindings(executionId: number): Observable<NpcBinding[]> {
    return this.http.get<NpcBinding[]>(`${this.apiUrl}/${executionId}/npcs`);
  }

  autoBindNpcs(executionId: number): Observable<BindingResult> {
    return this.http.post<BindingResult>(`${this.apiUrl}/${executionId}/npcs/autobind`, {});
  }

  setNpcHost(executionId: number, npcId: string, hostName: string): Observable<void> {
    return this.http.put<void>(`${this.apiUrl}/${executionId}/npcs/${npcId}/host`, { hostName });
  }

  // Terrain
  getTerrain(executionId: number): Observable<ExecutionTerrain> {
    return this.http.get<ExecutionTerrain>(`${this.apiUrl}/${executionId}/terrain`);
  }

  buildTerrain(executionId: number): Observable<ExecutionTerrain> {
    return this.http.post<ExecutionTerrain>(`${this.apiUrl}/${executionId}/terrain`, {});
  }

  teardownTerrain(executionId: number): Observable<ExecutionTerrain> {
    return this.http.delete<ExecutionTerrain>(`${this.apiUrl}/${executionId}/terrain`);
  }

  /** GraySpace's map layer (GeoJSON) with this run's enclave. */
  getTerrainMap(executionId: number): Observable<TerrainMapLayer> {
    return this.http.get<TerrainMapLayer>(`${this.apiUrl}/${executionId}/terrain/map`);
  }
}
