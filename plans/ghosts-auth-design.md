# GHOSTS Authentication and Roles: Design

2026-11-30. **Draft for review.** It implements Crucible's shared
[authentication spec](https://github.com/cmu-sei/crucible-development/blob/main/design-specs/dotnet/authentication.md)
(`design-specs/dotnet/authentication.md` in crucible-development). Read that first. This document covers only what
is particular to GHOSTS: which endpoints are open, which permissions each one needs, and what changes in the API,
the UI and GHOSTS's integrations.

It is the design behind 2.4 in the [shared range checklist](ghosts-shared-range-checklist.md). Two things here differ
from that checklist and its [prompt](ghosts-shared-range-claude-prompt.md):

- **`Local` mode needs a users page.** The prompt puts user-management screens out of scope.
- **Schema changes use idempotent DDL.** The prompt asks for EF migrations, but GHOSTS has had none since `aa1f5ea4`.
  New tables follow what `DbInitializer` does today.

Both documents change to match once this design is agreed.

## Modes in GHOSTS

`Authorization:Mode` defaults to `None`, so a fresh install needs no Keycloak and behaves as it does now, except that
the caller is an administrator instead of `anonymous`.

| | `None` (default) | `Local` | `Keycloak` |
|---|---|---|---|
| Browser | No sign-in; administrator. `X-Forwarded-User` names the user. | GHOSTS sign-in form | Keycloak sign-in through `/api/auth/login` |
| NPC clients | Open | Open | Open |
| Pandora, n8n, MCP | Need nothing | API key | API key, or a Keycloak service account |

The first administrator in `Local` mode comes from `Authorization:Local:AdminUsername` and `AdminPassword`. These
keys replace `InitSettings:AdminUsername` and `AdminPassword`, which nothing reads today.

## What Stays Open

These endpoints take no credentials in any mode. NPC clients send no credentials and can't be changed on machines
that are already deployed; the other endpoints have their own reasons, given below.

| Endpoint | Why |
|---|---|
| `GET api/clientid` | Client report-in |
| `POST api/clientresults` and `api/clientresults/secure` | Client report-in |
| `POST api/clientsurvey` and `api/clientsurvey/secure` | Client report-in |
| `POST api/clienttimeline` | Client report-in |
| `GET api/clientupdates` | Client report-in |
| `/clientHub` and `/api/clientHub` (SignalR, including WebSockets) | Client live connection |
| `GET server` | Version for the footer, and a health check |
| `stubs/grayspace/**` | The GraySpace simulator checks its own `TerrainProvider:Token` |
| `/swagger/**` | The API's description holds no data, and the MCP tool reads it |

These client endpoints already trust the `ghosts-*` headers, and that doesn't change: any machine that reaches them
can report as any client. Closing that gap needs per-client credentials, which the clients don't have. It's a later
change, outside this design.

## Permissions

GHOSTS's permissions, with the app-wide roles that hold them. "Member" means a scenario membership, as defined in the
shared spec: Owner, Editor, Deployer or Participant.

| Area | Endpoints | Read | Write |
|---|---|---|---|
| Machines and groups | `api/machines/**`, `api/machinegroups/**`, `api/machineupdates/**`, `api/trackables/**`, `api/surveys/**` | Range Operator, Content Developer | Range Operator |
| Timelines sent to machines | `api/timelines/**` | Range Operator, Content Developer | Range Operator |
| Saved timelines | `api/savedtimelines/**` | Range Operator, Content Developer | Content Developer |
| Webhooks | `api/webhooks/**` | Administrator | Administrator |
| NPCs | `api/npcs/**`, `api/npcsgenerate/**`, `api/social/**`, `api/npcchat/**` | Range Operator, Content Developer, Integration | Content Developer (Integration: see below) |
| ATT&CK | `api/attack/**` | Any signed-in user | `POST api/attack/import`: Administrator |
| Objectives and hypotheses | `api/objectives/**`, `api/hypotheses/**` | Content Developer | Content Developer |
| Scenarios | `api/scenarios` (list, get, document) | Members; Range Operator; Content Developer for published scenarios | |
| | `POST api/scenarios`, `validate`, `import` | | Content Developer |
| | `PUT api/scenarios/{id}`, `api/scenarios/{id}/builder/**` | Members | Owner, Editor |
| | `POST {id}/publish`, `DELETE {id}`, members | | Owner |
| AI authoring | `api/scenario-authoring/**` | Content Developer | Content Developer |
| Executions | `api/executions` (list, get, events, metrics, beliefs, map, state) | Members of the execution's scenario; Range Operator | |
| | create, start, pause, stop, cancel, terrain, NPC binding | | Owner, Deployer; Range Operator |
| | `timeline-items/{itemId}/decision` and `/response` | | Any member (taking part) |
| n8n animations | `api/animations/**` | Range Operator | Range Operator |
| Users and API keys | `api/users/**` (`Local` mode only) | Administrator | Administrator |

Administrators hold every permission. Each scenario-scoped check uses the execution's `ScenarioId` to find the
scenario.

**Integration.** The `Integration` role covers what Pandora and n8n call today:

- `GET api/npcs/lookup`, `api/npcs/list`, `api/npcs/{id}`, and that NPC's `connections`, `activity`, `beliefs`,
  `preferences` and `knowledge`;
- `POST` to those NPC sub-resources.

It can't create or delete NPCs. The MCP tool authors scenarios, so its key is a `Content Developer`.

**Hubs.** The `ActivityHub` needs NPC read. The `ScenarioBuilderHub` needs to be a member of the scenario named in
`?scenarioId=`; changing the scenario through it needs Owner or Editor. The `ExecutionHub` needs to be a member of
the scenario of the execution named in `?executionId=`. All three are checked when the connection opens.

## API Changes

- **The login code.** `Infrastructure/Auth/` takes the login code from Chronicle and Scenario Builder (`Login.cs` and
  `SwaggerLogin.cs`), adds `Local` mode and API keys, and replaces `CurrentUser`.
  - The caller's username comes from the session, the token or the API key's name.
  - `X-Forwarded-User` counts only in `None` mode.
  - `CurrentUser.Anonymous` goes. The pipeline runs `UseAuthentication`, then the cross-site check, then
    `UseAuthorization`, after `UseCors` and before the controllers and hubs.
- **Permissions in code.** Each controller action carries `[Authorize(Policy = ...)]` with a GHOSTS permission:
  `ViewMachines`, `ManageMachines`, `EditScenarios` and so on. The open endpoints carry `[AllowAnonymous]`. One
  authorization handler maps roles to permissions. Scenario-scoped checks go through a `ScenarioAccess` service.
  `ScenarioVisibilityFilter` becomes that service's filter and applies to every scenario and execution route.
- **Memberships.** A `scenariomemberships` table (`scenarioid`, `username`, `role`), created with
  `CREATE TABLE IF NOT EXISTS` in `DbInitializer`.
  - On first start, each scenario's `author` becomes its `Owner`.
  - The `author` column stays, for display.
  - Published scenarios stay visible to Content Developers and Range Operators, as `IsVisibleTo` allows today.
- **Users.** In `Local` mode, a `users` table as the shared spec describes, created the same way. In other modes,
  the table is created but stays empty.
- **CORS.** CORS keeps `SupportsCredentials`. In a deployment the UI and API share an origin, so CORS matters only
  in development.
- **Testable startup.** `Program.Main` gets a `BuildApp(args, configure)` method that a `WebApplicationFactory` test
  host can call. The test host swaps Npgsql for the in-memory provider and leaves out the hosted services. This is
  the one refactor this design needs, and it is kept to startup.

## UI Changes

- **Signing in.**
  - `MeService` loads `GET api/me` before the app starts, next to `ConfigService`.
  - An HTTP interceptor sends any 401 to sign-in: in `Keycloak` mode by redirecting to `/api/auth/login`, and in
    `Local` mode to a new `/login` route with the sign-in form.
- **The profile menu.** It goes in the navigation bar, beside the theme toggle. It shows the user and their roles, a
  sign-out option, and "change password" in `Local` mode. In `None` mode it shows "Sign-in is off".
- **What each user sees.** Tabs and buttons are hidden by `permissions`. Machines, timelines and n8n need Range
  Operator; scenario editing needs Owner or Editor; publishing and members need Owner.
  - The API enforces the same rules.
  - Routes get a guard that waits for `MeService`, so a direct link to a page the user can't use shows "You don't
    have access" instead of a broken page.
- **Admin screens.**
  - A members panel on the scenario page lets Owners add a username with a role.
  - A users page under an admin menu (`Local` mode only) lets Administrators add users, disable them, reset
    passwords and assign roles.
- **Live connections.** SignalR connections and NPC photo `<img>` requests reach the API through the same origin and
  carry the cookie. No token code is needed.

## Integrations

| Caller | Change |
|---|---|
| NPC clients (Universal, Windows, Lite) | None |
| Pandora | Sends `Authorization: Bearer $GHOSTS_API_KEY` when the variable is set (`GhostsService.cs`) |
| n8n workflows | Their HTTP Request nodes send `Bearer {{$env.GHOSTS_API_KEY}}`. The n8n container already lets nodes read env vars. |
| MCP tool | None; it already sends `GHOSTS_API_TOKEN` as a bearer token |
| Live acceptance tests | Send `GHOSTS_LIVE_API_KEY` when set |

GHOSTS's own AppHost sets one development key for each caller. It can set `Authorization__Mode` to try the other
modes.

## Tests

The tests add `Microsoft.AspNetCore.Mvc.Testing` and run in a `WebApplicationFactory` host with a test
authentication handler:

- Every open endpoint answers without credentials in `Local` and `Keycloak` modes, and so does the client hub's
  negotiate request.
- Each permission row has one allowed caller and one refused caller.
- An Integration key can't create an NPC or read machines.
- Each membership role passes its own checks and fails the others.
- In `None` mode, every protected endpoint answers.
- Keycloak failures never produce an administrator: a bad token, an expired token, an unreachable authority, and
  `Mode=Keycloak` with no `Authority`.
- `Local` mode: sign-in, a wrong password, lockout, and a disabled user.

The checklist's integration checks are then run by hand in crucible-development in each mode, and recorded in the
pull request:

- a client reporting in;
- live updates;
- Pandora and n8n calls;
- a real Keycloak sign-in.

## As Built

Where the implementation differs from or adds to the design above:

- `POST`/`PUT`/`DELETE api/executionmap/features/**` name a feature, not an execution, so they can't be checked per
  scenario. They need the app-wide `RunAnyExecution` permission (Range Operator). Reads go through the execution.
- The hubs refuse a connection without its id: `ScenarioBuilderHub` without `?scenarioId=` is for Administrators
  only, and `ExecutionHub` without `?executionId=` for Administrators and Range Operators.
- The users page is reached from the profile menu's **Users** entry.
- `Authorization:Local:ResetAdminPassword` is the supported recovery for a forgotten or locked-out administrator.
- An AI authoring session belongs to the user who created it (`authoring_sessions.createdby`, with their roles as of
  their latest turn in `createdbyroles`); only they and Administrators can use it. Its tools act as that user:
  `scenario_list` lists what `GET api/scenarios` would, and a tool on a scenario they can't see says it doesn't exist.
  Reading tools need View, and validating (which can add sources) needs Edit. A session from before this change has
  no creator: it belongs to its scenario's Owners, the first of them to run a turn adopts it, and until then its
  tools reach no scenario.
- `CurrentUser.Anonymous` stays, as the name for work done outside a request, such as seeding.
- In `None` mode everyone is an Administrator, so every draft is shown to everyone. Before, a draft was shown only to
  the author named by `X-Forwarded-User`.

## Order of Work

1. The modes, the API key and the open endpoints, with the profile menu and sign-in.
2. Permissions and memberships, with the members panel and the users page.

Each step is one pull request.
