# GHOSTS Frontend

The GHOSTS Frontend is an Angular 22 single-page application that provides a management interface for the GHOSTS framework. It communicates with the GHOSTS API via REST and SignalR WebSocket.

**Docker image:** `dustinupdyke/ghosts-frontend` (port 4200 / 80 inside container)
**Source:** `src/Ghosts.Frontend/`

---

## Installation

The frontend is included in the standard `docker-compose.yml`. No separate setup is required.

To run it standalone:

```yaml
ghosts-frontend:
  image: dustinupdyke/ghosts-frontend
  container_name: ghosts-frontend
  ports:
    - "4200:80"
  environment:
    API_URL: http://YOUR-API-HOST:5000/api
    N8N_API_URL: http://YOUR-N8N-HOST:5678
    GRAFANA_URL: http://YOUR-GRAFANA-HOST:3000
```

### Local Development

```bash
cd src/Ghosts.Frontend
npm install
npm start        # serves on http://localhost:4200 with hot reload
npm run build    # production build to dist/
npm test         # run unit tests
```

Edit `src/assets/config.json` to point at your API:

```json
{
  "apiUrl": "http://localhost:5000/api",
  "n8nApiUrl": "http://localhost:5678",
  "grafanaUrl": "http://localhost:3000"
}
```

---

## Features

The top bar holds Objectives, Scenarios, Executions and Assessment on the left, and NPCs, Timelines and Workflows on the right. NPCs and Timelines each have a dropdown for their related pages.

### Objectives

Define training objectives and track them across runs:

- Types: MET, JMET, Rehearsal, Onboarding, Tool Training
- Priority, success criteria, assignee, and nested sub-tasks
- Status: Draft, Active, Achieved, Partially Met, Not Met
- Score each task Trained, Practiced, or Untrained

### Machines

View all registered GHOSTS client machines. From the machine list you can:

- Search by name, ID, or status
- View a machine's full activity history
- Push a new timeline update to a specific machine
- Add machines to groups
- View the machine's current timeline and survey data

### Machine Groups

Organize machines into groups for bulk operations:

- Create, rename, and delete groups
- Add or remove machines from a group
- Deploy a timeline to all machines in a group simultaneously

### Timelines

Browse and manage timeline templates:

- View all timeline handler definitions
- Create new timelines or edit existing ones
- Assign a timeline to a specific machine or group

See [timeline configuration](api/timelines.md) for the timeline JSON format.

### NPCs

Manage generated NPC personas:

- Browse all NPCs with their profile attributes (name, rank, unit, career, etc.)
- View an NPC's social connections and relationships
- Generate new NPCs using the Animator (configurable count and parameters)
- View and assign NPC actions via the NPC action menu

### Scenarios

Scenarios are built in Mission Control, not here. The Scenarios page lists the scenarios GHOSTS holds, read-only:

- A scenario made in GHOSTS before can be viewed (its timeline, parameters and technical environment). It can no
  longer be executed: executions come only from Mission Control.
- A scenario from Mission Control is the thin row GHOSTS keeps for its executions, made when GHOSTS builds the first of
  them: a scenario that has not been executed is not listed. It is marked **Mission Control** and names its Chronicle
  record. Its executions are created and controlled in Mission Control.
- An Owner manages the scenario's members on its **Members** tab.

### Executions

Follow executions live. An execution comes from Mission Control through Chronicle (see [Chronicle](api/chronicle.md));
one made in GHOSTS before is still listed, but none can be made here.

- Start, pause, stop, cancel or delete an execution that was made in GHOSTS before
- Tabs for Timeline, Overview, Events, Metrics, NPCs, and Terrain
- Set and clear flags; mark manual timeline items complete
- Open the run on a full-screen map

An execution from Mission Control says so in the list and on its page, with its Chronicle execution record and the
scenario record it was executed from. It has no Start, Pause, Stop, Cancel or Delete buttons here: Mission Control
starts, pauses and ends it, and GHOSTS follows. Its **Planned events** tab lists every planned event in the record, in
time order, with:

- **Carried out by**: GHOSTS by a workflow, GHOSTS by an NPC action, or Not GHOSTS' (another app's or a person's,
  such as exercise control's);
- **How**: GHOSTS's own sentence and the workflow ref or NPC handler;
- **Assignment**: Confirmed, Proposed (a model's match waiting for a person to confirm it in Mission Control) or a
  drafted workflow waiting for approval;
- **State**: the timeline item's status (Pending, Completed, Failed, Skipped...), or Not scheduled for an event GHOSTS
  hasn't confirmed yet.

The tab reads the record from Chronicle each time (`GET /api/executions/{id}/chronicle`). When Chronicle can't be read,
it says so and lists only the events GHOSTS has items for.

### Assessment

Embedded Grafana panels for all runs, plus run-specific panels when you pick a run.

### Activities and Social

Under the NPCs menu:

- **Activities Overview**: NPC activity list
- **Live Network**: live graph of NPC activity, opened in its own tab
- **Social**: each NPC's knowledge topics, preferences, and connections

### Workflows (n8n)

Schedule n8n webhook-triggered workflows on a cron schedule:

- Browse active n8n workflows fetched from the n8n API
- Select a webhook workflow and set a cron schedule (5- or 6-field)
- The GHOSTS API calls the workflow's current webhook URL at each scheduled time
- A live execution log (via SignalR) shows each result: timestamp, workflow name, HTTP status, and any error detail
- Stop a running schedule at any time

**Prerequisites:** Set `N8N_API_URL` and `N8N_API_KEY` environment variables on the GHOSTS API container. Workflows must be **Active** in n8n (the toggle in the n8n workflow editor) before scheduling.

Below the scheduler:

- **Drafted workflows waiting for approval.** When nothing in the catalog fits an NPC event from Mission Control,
  a model drafts a workflow for it (see [Chronicle](api/chronicle.md#drafts-wait-for-a-person)). Each draft names its
  event and record, says what it handles and takes, and can be opened to read the n8n workflow itself. **Approve**
  imports it into n8n, adds it to the catalog and confirms GHOSTS's assignment of the event. **Reject** sets it aside
  and withdraws the assignment. Decided drafts are listed underneath.
- **Workflow catalog.** Each workflow GHOSTS matches events against: the shipped ones and approved drafts, with the
  channels and actions it handles, its inputs and what it does.

---

## Real-Time Updates

The frontend maintains a SignalR WebSocket connection to `/api/hubs/activities` for:

- Live NPC animation events (social graph updates, belief changes, chat messages)
- Workflow execution results from the scheduler
- Machine connectivity events

The execution pages connect to `/api/hubs/execution?executionId=…`.

---

## Appearance

The UI has light and dark themes. It follows the operating system setting until you use the toggle at the right of the top bar; that choice is saved in the browser. Colours are CSS custom properties (`--gh-*`) defined in `src/styles.scss`, and Angular Material is themed from them.

---

## Architecture Notes

- **Standalone Angular components** throughout — no NgModules.
- **Signals** (`signal()`, `computed()`) used for reactive state; compatible with `ChangeDetectionStrategy.OnPush`.
- **Material Design** components via `@angular/material`.
- Runtime configuration is loaded from `/assets/config.json` before the application bootstraps, making it possible to inject environment-specific URLs into the Docker image at startup via the `docker-entrypoint.sh` script.
