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
| `ScenarioAuthoring:Model` | The Bedrock model that matches prose events and drafts workflows (default `us.anthropic.claude-sonnet-5-5`). Empty: no model is asked. The section keeps its old name; it also takes `Region` (`us-east-1`) and `RequestTimeoutSeconds` (`300`). Credentials come from `AWS_ACCESS_KEY_ID` and `AWS_SECRET_ACCESS_KEY` or the default AWS credential chain |

Under Aspire, `src/apphost` passes `Chronicle:Url` and the `ChronicleApiKey` parameter to the API as `Chronicle__Url`
and `Chronicle__ApiKey`.

## What GHOSTS reads

- **`GET /api/chronicles/stream`:** the stream of records. GHOSTS follows the entries of every record it hears of that
  isn't archived.
- **`GET /api/chronicles/{id}/entries/stream?audience=designer&after={n}`:** each record's entries. GHOSTS keeps the last
  entry it handled in `chronicle_cursors`, so after a restart it carries on from there. An entry it hears twice changes
  nothing.
- **`GET /api/chronicles/{id}?audience=designer`:** the whole record, when GHOSTS decides how to carry out its events,
  builds an execution or brings its timeline up to date.

GHOSTS reads as `designer`, since Mission Control marks some scenario types' events designer-only and GHOSTS must see an
event to carry it out. The Integration role gives its key that rung.

## Deciding how GHOSTS carries out events

For each record's planned events, GHOSTS decides which are NPC activity and how it will carry each out. It publishes
each decision into the same record as an As Built `assignment` with `by: ghosts` (id `as-ghosts-{plannedEventId}`).
It does this when it first follows a record, and again whenever a planned event, a persona or a persona pool is added,
changed or removed. Mission Control writes a scenario's record after every edit, so GHOSTS waits until a record's
entries have been quiet for five seconds and then decides once, from the record as it stands.

- **Whose event it is.** An event whose actor (`inject.from`, or `influence.actorId`) is a persona or persona pool of the
  record, by id or name, is NPC activity. An event from anyone else is left alone: it gets no assignment from GHOSTS. A
  cyber event with no actor is left to other apps.
- **Pass one: the structured fields.** An NPC event's channel and action (the influence action, or the channel's usual
  action: email send, chat post, social post, document or file drop) are matched against the workflow catalog
  (`GET /api/animations/workflows/catalog`). A match is published as `state: confirmed`, with `how` "{workflow name}
  workflow" and the workflow's ref as `reference`. An event on the `web` channel is something NPCs do on their machines:
  its reference is `npc:BrowserFirefox`, and the execution sends it to its NPCs.
- **Pass two: a model, for prose.** An event that names no actor is only prose. When a model is configured
  (`ScenarioAuthoring:Model`, called through Bedrock), the model decides whether it is NPC activity and chooses a
  workflow from the catalog. Its choice is published as `state: proposed`. With no model configured, the event is left
  unassigned.
- **Drafting.** When an NPC event fits nothing in the catalog, and a model is configured, the model drafts an n8n
  workflow and its catalog entry, using the shipped event workflows as examples. GHOSTS checks the draft: one POST
  webhook whose path is the entry's ref and which answers when the last node finishes (`responseMode: lastNode`, so a
  step that fails is reported as the event failing), a ref nobody else has, connections between nodes that exist, and an entry that
  says what it handles and does. It stores a draft that passes in `workflow_drafts` and publishes the assignment as
  `state: needsApproval`. A draft that fails the checks is not kept, and the event stays unassigned. When the event
  changes and is drafted again, the new draft has its own id and the one that waited is superseded, so approving the
  draft a person looked at can't approve a different workflow.
- **An event with no time GHOSTS can keep.** GHOSTS schedules by offset only. An NPC event with no `offset` is not
  scheduled, and one whose offset is negative or can't be read is refused. Neither is confirmed: the assignment is
  published as `state: needsApproval` with no `reference`, and its `how` says why, starting "Not scheduled:" or
  "Refused:". Mission Control can't confirm such an assignment; giving the event a time settles it, and it is then
  decided as above. No model is asked about such an event, so a prose event with no time gets no assignment until it
  has one. An assignment that a person confirmed is replaced the same way when its event loses its time.

GHOSTS keeps a fingerprint of what it decided from in `chronicle_matches`. That is the event's title, inject,
influence, cyber event and expected response, and whether its actor is a persona or pool, not its time or phase. An
event is decided again only when these change, so an event whose actor becomes a persona later is decided then.
Having no time GHOSTS can keep is part of the fingerprint too. A changed decision revises the one assignment. An event
that is removed has its assignment retracted, any draft waiting for it set aside and its fingerprint forgotten, so an
event that is put back is decided again. An assignment of GHOSTS's that a person has confirmed is kept as the person
left it.

An execution record carries the assignments copied from its scenario, and its execution uses those: only
`state: confirmed` ones become items. Events the scenario record already decided, and whose assignments were copied,
are not decided again. An event decided in the scenario after the execution record was made has no copied assignment, so
it is decided in the execution's record, as is an event added during the execution.

### Drafts wait for a person

Nothing a model drafted reaches n8n or runs until a person approves it. Its assignment is `needsApproval`, which an
execution doesn't carry out, and it isn't in the catalog. Even if a person confirms that assignment in Mission Control,
no item is made for it until the draft is approved here. The endpoints, each needing `ManageAnimations`:

| Endpoint | What |
|---|---|
| `GET /api/animations/workflows/drafts` | The drafts, newest first, without their workflows |
| `GET /api/animations/workflows/drafts/{id}` | One draft, with its workflow |
| `POST /api/animations/workflows/drafts/{id}/approve` | Imports the workflow into n8n through its API (`N8N_API_URL`, `N8N_API_KEY`) and activates it. The draft joins the catalog, and its assignment is revised to `confirmed` |
| `POST /api/animations/workflows/drafts/{id}/reject` | Sets the draft aside and retracts its assignment |

A draft can be approved only while its event is what it was drafted for: one whose event has no time GHOSTS can keep,
or has changed or gone since, is refused (409) until the event is that again. A change of time alone doesn't count.

Approving the same draft again doesn't import it a second time. It publishes the assignment again, in case that
failed the first time, and settles the copies again. A draft's `assignmentConfirmedAt` is empty until Chronicle has
taken the confirmation in the draft's own record, and the frontend offers **Confirm assignment** for an approved draft
until then. It says nothing of the copies in execution records, which are settled on their own (below). Approving
again is not refused when the event has changed since: nothing is published for the changed event, which GHOSTS
decides when it next matches the record, so `assignmentConfirmedAt` stays as it was, and a copy is confirmed only in
an execution record whose event is still what the draft was made for.

Chronicle copies a scenario's assignments into an execution record once, when the record is made. So approving or
rejecting a draft also confirms or retracts the copies of its assignment that still need approval in the scenario's
execution records that are not over, and an execution record GHOSTS first hears of later is brought up to date when
its events are matched. A draft that is set aside, because its event was removed from the scenario or changed so that
something else carries it out, can no longer be approved, so the copies of its assignment are retracted the same way.
A copy that could not be reached then is tried again each time the scenario's record is matched, until every one is
settled. A draft keeps waiting, with its copies, while its event only has no time; and when an event's time is cleared
and set again with nothing else changed, GHOSTS makes the decision it made before, a person's approval or rejection
of a draft included, without asking a model again.
GHOSTS knows a copied event from the execution record's own history: the event was added, then GHOSTS's assignment
of it, and the event is still as it was added. It doesn't decide such an event again.

## An execution record

The first entry GHOSTS hears of an execution record (`role: execution`) makes a GHOSTS execution from it:

- **The scenario.** It goes under one thin scenario row for each Chronicle scenario (`scenarios.chronicleid`, the
  record's `seededFrom`). Permissions, duration and NPC seating all hang off a scenario. The row has no timeline of its
  own, and nobody is made its owner: an Administrator adds its members. The API refuses to delete it (409).
- **The timeline.** GHOSTS adds an item for each planned event that has an `assignment` with `by: ghosts` and
  `state: confirmed`. Nothing else becomes an item: the other events are for someone else to carry out. The item's time
  is the event's offset in whole minutes: GHOSTS carries an event out at the whole minute at or before its offset, so
  one at `00:05:30` happens at T+5m. An event with no offset, a negative one or one that can't be read gets no item
  until it has a time, whoever confirmed its assignment: it never happens at the start. Its extras hold the event's id, title, phase, expected response and inject, so the workflow
  webhook gets them. If the inject is from a persona, the persona's name is used, so a workflow can find the NPC playing
  it. An event with influence activity and no inject sends that in the inject's place: its text, its actor and its
  service. When the assignment has a `reference`, the item is carried out by that n8n workflow. Otherwise it goes to
  the execution's NPCs: the one playing the persona the event is from, or the members of the pool it is from, and a
  browser opens the address the event names. `execution_timeline_items.chronicleplannedeventid` records which event each item came from.
- **The NPCs.** GHOSTS creates one NPC for each persona in the World, named as the persona. Each persona pool also gets
  enough NPCs to make up its count. Their team is the pool's name.

If the record has already ended by the time GHOSTS hears of it, GHOSTS builds nothing.

`GET /api/executions` and `GET /api/executions/{id}` give such an execution's `chronicleId` and `scenarioChronicleId`,
and each timeline item its `chroniclePlannedEventId`. `GET /api/executions/{id}/chronicle` (needs the right to see the
scenario's executions; 404 for an execution made in GHOSTS) reads the record and lists every planned event with how it
maps, for a caller who may run the execution (Owner, Deployer, Range Operator, Administrator): GHOSTS reads the record
as a designer, so anyone else gets only the events GHOSTS has items for, with `recordRead` false. Each event has: `carrier` is `workflow`, `npcAction` or `notGhosts`, with GHOSTS's assignment `state`, `how` and `reference`, and
the item's id and status when there is one. When Chronicle can't be read, `recordRead` is false, `error` says why, and
the events are only those GHOSTS has items for. The frontend shows this on the execution's **Planned events** tab, and
has no start, pause or end buttons for these executions. The API refuses to start, pause, stop, cancel or delete one
(409).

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
counts it as already published. An entry Chronicle refuses for breaking a rule (422) is logged and given up on, so it
doesn't hold up the rest; when Chronicle doesn't answer, everything waits for the next round.

| What happened | Item |
|---|---|
| An item was carried out | `ghosts-result-{plannedEventId}`: a `cyberActivity` if the event has a cyber event, an `influenceActivity` if it has influence activity, and an `injectDelivery` otherwise, each with `plannedEventId` |
| An item failed | `ghosts-result-{plannedEventId}`: an `observation` by `ghosts` saying why, `about` the event. It has no `plannedEventId`, so Mission Control doesn't show the event as having happened |
| An NPC of the execution did something (`npc_activity`) | `ghosts-activity-{id}`: an `observation` by `ghosts` |
