export interface N8nWorkflow {
  id: string | number;
  name: string;
  active: boolean;
  createdAt?: string;
  updatedAt?: string;
  description?: string;
  isRunning?: boolean;
  webhookUrl?: string;
  n8nUrl?: string;
  url?: string;
  apiUrl?: string;
  parameters?: WorkflowParameters;
  nodes?: WorkflowNode[];
  triggerType?: WorkflowTriggerType;
}

export interface WorkflowParameters {
  path?: string;
  [key: string]: unknown;
}

export interface WorkflowNode {
  id?: string | number;
  name?: string;
  type?: string;
  parameters?: WorkflowParameters;
}

export interface N8nWorkflowListResponse {
  count?: number;
  data: N8nWorkflow[];
}

export interface N8nWorkflowRunResponse {
  success: boolean;
  executionId?: string | number;
  startedAt?: string;
}

export interface WorkflowControl {
  id: string;
  webhookUrl?: string;
  schedule?: string;
}

export type WorkflowTriggerType = 'webhook' | 'chat' | 'form';

/** One workflow's catalog entry: what it handles, the inputs it takes and what it does. Workflow is null for an approved draft. */
export interface WorkflowCatalogEntry {
  workflow?: string | null;
  ref: string | null;
  name: string;
  handles: { channel?: string | null; action?: string | null }[];
  inputs: { name: string; required: boolean; description: string }[];
  description: string;
}

export type WorkflowDraftStatus = 'Pending' | 'Approved' | 'Rejected' | 'Superseded';

/** A workflow a model drafted for a Chronicle event nothing in the catalog fits. None reaches n8n until a person approves it. */
export interface WorkflowDraft {
  id: string;
  chronicleId: string;
  plannedEventId: string;
  eventTitle: string;
  ref: string;
  name: string;
  status: WorkflowDraftStatus;
  n8nId?: string | null;
  createdAt: string;
  decidedAt?: string | null;
  decidedBy?: string | null;
  /**
   * When an approved draft's assignment was last confirmed in Chronicle. Empty on an approved draft means n8n has the
   * workflow but Chronicle did not take the confirmation, so approving it again is still needed.
   */
  assignmentConfirmedAt?: string | null;
  catalog: Partial<WorkflowCatalogEntry> | null;
  /** The n8n workflow itself; only when one draft is asked for. */
  workflow?: unknown;
}
