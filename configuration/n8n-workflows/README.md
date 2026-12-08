# GHOSTS n8n Workflows

The n8n workflows GHOSTS ships, and the catalog that describes them. The n8n provisioner
(`configuration/n8n-bootstrap/scripts/provision-n8n.sh`) imports every `*.json` file in this folder into n8n on
first boot and activates it; on every later boot `sync-workflows.mjs` brings an installed n8n's copy of each workflow
up to date with its file. A workflow added after first boot is not imported by either; import it by hand (below). Files ending in `.catalog.json` are catalog entries, not workflows, and both scripts skip them. The
`development/` folder holds older drafts; nothing imports them.

## The Workflows

### Carrying out an event

These take one event of an execution's timeline, sent by POST, and carry it out as one of the execution's NPCs.

| File | Webhook | Channel, action | What it does |
|---|---|---|---|
| `GHOSTS Send Email.json` | `POST /webhook/ghosts-send-email` | email, send | Records the email on the sending NPC as an `EmailSent` activity. Nothing delivers email from n8n yet, so it reaches no inbox. |
| `GHOSTS Post Chat Message.json` | `POST /webhook/ghosts-chat-message` | chat, post | Sends a Pandora direct message to each person in `to`, and records each as a `SocialMediaDirectMessage` activity. |
| `GHOSTS Post Social Media Event.json` | `POST /webhook/ghosts-social-post` | social, post | Publishes the post on Pandora as the sender, and records it as a `SocialMediaPost` activity. |
| `GHOSTS Drop File.json` | `POST /webhook/ghosts-drop-file` | document or file, drop | Uploads the content to Pandora as a text file named after the title, and records the file and its download link as a `FileDropped` activity. The file is not placed on any machine. |

Each runs the same way: read the execution's NPCs (`GET /api/npcs/list?executionId=…`), pick the one acting, act,
and record the activity on that NPC (`POST /api/npcs/{id}/activity`). The NPC acting is the one whose name matches
`from`, compared loosely (`harbor-master` matches "Harbor Master"); when none matches, the execution's first NPC acts
and `from` is still used as the sender's name. Pandora's theme is the event's channel when Pandora has a theme by that
name (`x`, `facebook`, `discord`...), otherwise Pandora's default.

### Background activity during an execution

These run on a schedule while an execution runs (a scenario's workflow bindings: `beliefs`, `social_graph`,
`super-looper`), or when a timeline item names them. They are GET webhooks and act for every NPC in the execution,
or a random handful of them.

| File | Webhook | What it does |
|---|---|---|
| `GHOSTS Belief.json` | `GET /webhook/beliefs` | Moves up to ten random NPCs' beliefs a step and saves them. |
| `GHOSTS Social Graph.json` | `GET /webhook/social_graph` | Connects up to ten random NPCs to others in the execution, and has them learn a topic from their connections. |
| `GHOSTS Post to Social Media.json` | `GET /webhook/super-looper` | Has each NPC write a short post about itself with a language model (Ollama), and posts it on Pandora. |
| `GHOSTS Connections.json` | `GET /webhook/2ce0663c-…` | Gives each NPC a new connection to another NPC in the execution. |
| `GHOSTS Preferences.json` | `GET /webhook/94358d00-…` | Has a language model infer one preference for each NPC and saves it. |

### Chat

Started from n8n's chat, not by scenario events.

| File | What it does |
|---|---|
| `GHOSTS NPC Chat.json` | A person chats with one NPC, in character, from `npc-chat.html?npcId=<guid>` (beside this README). |
| `GHOSTS Real-time Chat.json` | A chatbot that answers from documents loaded into Qdrant and posts its replies to Pandora. Shipped inactive. |

## The Webhook Contract

When an execution's clock reaches a timeline item whose automation is a workflow, the API's
`ExecutionWorkflowScheduler` finds the workflow in n8n by the item's workflow id: an n8n id, or a ref that matches
the workflow's webhook path or name. It activates the workflow if needed and calls its webhook with the method the
webhook node declares.

Every call carries the execution in the query string: `?executionId={id}&timelineItemId={id}`. GET workflows read
`executionId` from there and nothing else, and use it to list that execution's NPCs only.

A POST call also carries the event in a JSON body. The details come from the timeline item's extras; any the event
lacks are left out.

```json
{
  "executionId": 7,
  "timelineItemId": 42,
  "timelineItemNumber": 3,
  "description": "Berth schedule update",
  "assigned": "Green Cell",
  "plannedEventId": "pe-berth",
  "title": "Berth schedule changes",
  "channel": "email",
  "from": "harbor-master",
  "to": ["office-staff", "port-security"],
  "content": "Updated berth schedule attached.",
  "targets": { "pools": ["office-staff"], "segments": [], "hosts": [] },
  "expectedResponse": "Staff acknowledge the change"
}
```

| Field | From |
|---|---|
| `executionId`, `timelineItemId`, `timelineItemNumber`, `description`, `assigned` | The timeline item |
| `plannedEventId` | The event's id (`extras.id`), the planned event's id in Chronicle |
| `title` | `extras.title`, else the item's description |
| `channel`, `from`, `to`, `content` | `extras.inject`, in Chronicle's `plannedEvent.inject` shape; `to` is a list. An event from Chronicle with influence activity and no inject sends that here: its text as `content`, its actor as `from` and its service (else `chat` or `social`) as `channel` |
| `targets` | `extras.execution.targets`: pools, segments, hosts or NPC names |
| `expectedResponse` | `extras.expectedResponse` |

A workflow on a schedule is always called by GET, so only point-in-time items reach a POST workflow with a body.
The event workflows (the POST ones) answer when their last node finishes (`"responseMode": "lastNode"` on the webhook
node), so a step that fails makes n8n answer with an error and the item is marked failed, not completed. The GET
workflows answer as soon as they are called, n8n's default, so their items are marked completed when n8n accepts
the call.

Workflows reach the GHOSTS API at `http://ghosts-api:5000` and send `Authorization: Bearer $GHOSTS_API_KEY` when the
n8n container has that variable (an API key with the `Integration` role; see `docs/core/authentication.md`). They
reach Pandora at `$env.PANDORA_URL`, set on the n8n container. `src/Ghosts.Api.Tests/N8nWorkflowTests.cs` checks
both, and that every NPC list is scoped to the execution.

## The Catalog

Beside each workflow is `{workflow}.catalog.json`, which says what it handles, the inputs it takes and what it does:

```json
{
  "ref": "ghosts-send-email",
  "name": "Send an email",
  "handles": [{ "channel": "email", "action": "send" }],
  "inputs": [
    { "name": "executionId", "required": true, "description": "The execution, from the query string..." },
    { "name": "to", "required": true, "description": "Who it is for: names, roles or teams." }
  ],
  "description": "Records an email from the sending NPC... recorded on the NPC, not put in anyone's inbox."
}
```

- `ref` is what a timeline item's workflow id names: the webhook path. A workflow no event starts has none.
- `handles` lists the events it carries out: a channel (`null` for background activity) and an action.
- `inputs` are the fields it reads: from the POST body, or `executionId` from the query string.
- `description` says in plain words what it does, including when it only records the activity on the NPC.

The API embeds the entries at build time (`Ghosts.Api.csproj`) and lists them at
`GET /api/animations/workflows/catalog` (permission `ManageAnimations`). A new workflow needs an entry beside it:
`src/Ghosts.Api.Tests/WorkflowCatalogTests.cs` fails when a workflow has none, when an entry's ref isn't its
workflow's webhook path, or when an event workflow lists an input it never reads.

The endpoint also lists the workflows a person approved from a model's drafts; their `workflow` is `null`, because they
live only in n8n and the database. The API embeds the workflow files too: a model drafting a new workflow is shown the
event workflows (those with a POST webhook) and their entries as examples. See `docs/core/api/chronicle.md`.

## Importing by Hand

To add a workflow to an n8n that was provisioned before the workflow shipped: in n8n, Workflows, Import from File,
choose the `.json` file, then activate it.

## License

These workflows are part of the GHOSTS framework.
Copyright 2017 Carnegie Mellon University. All Rights Reserved. See LICENSE.md file for terms.
