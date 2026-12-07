# Chronicle

Chronicle holds the record of a scenario and of each of its executions (spec 0.4). Mission Control writes a scenario's
plan there and controls each execution. GHOSTS follows Chronicle, carries out the events assigned to it, and publishes
what happened. GHOSTS never calls Mission Control, and Mission Control never calls GHOSTS.

GHOSTS has its own small client for Chronicle's HTTP API, in `src/Ghosts.Api/Infrastructure/Chronicle`. Its image build
can't see the Ranger repo, so it doesn't use `Chronicle.Client`.

## Settings

| Setting | What |
|---|---|
| `Chronicle:Url` | The Chronicle API, for example `http://localhost:5285`. When it is empty, the link is off and nothing else changes |
| `Chronicle:ApiKey` | A key from Chronicle's `Authorization:ApiKeys`, sent as `Authorization: Bearer`. Name it `ghosts` and give it the Integration role, so it can read every record and is the author of what GHOSTS publishes |

Under Aspire, `src/apphost` passes `Chronicle:Url` and the `ChronicleApiKey` parameter to the API as `Chronicle__Url`
and `Chronicle__ApiKey`.

## What GHOSTS reads

- **`GET /api/chronicles/stream`:** the stream of records. GHOSTS follows the entries of every record it hears of that
  isn't archived.
- **`GET /api/chronicles/{id}/entries/stream?audience=excon&after={n}`:** each record's entries. GHOSTS keeps the last
  entry it handled in `chronicle_cursors`, so after a restart it carries on from there. An entry it hears twice changes
  nothing.
- **`GET /api/chronicles/{id}?audience=excon`:** the whole record, when GHOSTS builds an execution or brings its timeline
  up to date.

Scenario records are only followed for now. Matching their events to workflows, and publishing assignments for them,
comes later.

## An execution record

The first entry GHOSTS hears of an execution record (`role: execution`) makes a GHOSTS execution from it:

- **The scenario.** It goes under one thin scenario row for each Chronicle scenario (`scenarios.chronicleid`, the
  record's `seededFrom`). Permissions, duration and NPC seating all hang off a scenario. The row has no timeline of its
  own.
- **The timeline.** GHOSTS adds an item for each planned event that has an `assignment` with `by: ghosts` and
  `state: confirmed`. Nothing else becomes an item: the other events are for someone else to carry out. The item's time
  is the event's offset. Its extras hold the event's id, title, phase, expected response and inject, so the workflow
  webhook gets them. If the inject is from a persona, the persona's name is used, so a workflow can find the NPC playing
  it. When the assignment has a `reference`, the item is carried out by that n8n workflow. Otherwise it goes to the
  execution's NPCs. `execution_timeline_items.chronicleplannedeventid` records which event each item came from.
- **The NPCs.** GHOSTS creates one NPC for each persona in the World, named as the persona. Each persona pool also gets
  enough NPCs to make up its count. Their team is the pool's name.

If the record has already ended by the time GHOSTS hears of it, GHOSTS builds nothing.

While the execution runs, a planned event or assignment that is added or changed brings the timeline up to date. A new
assigned event becomes a new item. A changed event updates its item, as long as the item hasn't been carried out yet.
If an event's assignment is withdrawn before the event is carried out, its item is marked Skipped.

## Milestones

Mission Control's milestones drive the execution through `ExecutionService`:

- `start` starts it;
- `pause` pauses it;
- `resume` resumes it;
- `end` completes it.

The clock is set from each milestone's `at`, so a milestone that arrives late doesn't shift the clock. GHOSTS never
starts one of these executions itself. It doesn't complete one when its last item is done, either: it waits for the end
milestone.

## What GHOSTS publishes

Every few seconds, GHOSTS publishes As Run entries into the execution's record, as `ghosts`. Each published item has an
id built from what it reports, so if GHOSTS publishes one twice, Chronicle refuses the copy (`ID_TAKEN`) and GHOSTS
counts it as already published.

| What happened | Item |
|---|---|
| An item was carried out | `ghosts-result-{plannedEventId}`: a `cyberActivity` if the event has a cyber event, an `influenceActivity` if it has influence activity, and an `injectDelivery` otherwise, each with `plannedEventId` |
| An item failed | `ghosts-result-{plannedEventId}`: an `observation` by `ghosts` saying why |
| An NPC of the execution did something (`npc_activity`) | `ghosts-activity-{id}`: an `observation` by `ghosts` |
