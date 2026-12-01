# Claude prompt: GHOSTS shared range readiness

Use the following prompt from the GHOSTS repository root.

---

Implement GHOSTS shared range readiness in this repository. Work through discovery, implementation, verification and documentation in this invocation. Produce reviewable changes, not just a plan.

Read `AGENTS.md`, `CLAUDE.md`, any instructions applying to files you touch, and `plans/ghosts-shared-range-checklist.md` first. Respect existing changes in the working tree. Keep changes small, follow existing patterns, and do not refactor unrelated code.

## Outcome and scope

GHOSTS must work in the shared development environment: clients receive and execute work, results reach the API and frontend, and live updates work. Add optional Keycloak authentication and support serving GHOSTS under `/ghosts`.

Complete the core integration and authentication work first, then path support in the same invocation where unblocked. The sprint checklist calls path support stretch work; it is still part of this implementation request. Report any incomplete part explicitly.

Make changes in GHOSTS only. Inspect available sibling repositories and documentation to understand integration contracts, but do not change RangerAI, GraySpace, Player or shared Keycloak configuration without the required ownership and approval. Record any changes those repositories need.

Out of scope:

- RangerAI's per-exercise GraySpace deployments (4.3).
- GHOSTS As Run recording (6.5).
- A custom identity provider, or new role-management infrastructure. (`Local` mode's users page is in scope: see [the auth design](ghosts-auth-design.md).)
- Kubernetes packaging and deployment (1.4 and 6.1), pending Fortress's image requirements and an approved deployment design.
- Connecting to Fortress, deploying there, or using its credentials.

## Start with a short audit

Inspect the current implementation before adding anything. Locate the Aspire AppHost, API startup and middleware, frontend configuration, SignalR hubs, client work/retrieval and reporting paths, and Pandora and n8n integrations. Identify existing authentication, authorization and path-base support and reuse it where appropriate.

Record the services, ports, storage and external connections needed to run GHOSTS. Establish the existing local behavior using the repository's documented startup commands. For any bug you fix, reproduce it first.

Before editing multiple files, state the implementation plan, assumptions and exact verification commands. Review the repository's freeze rules. If they prevent the requested feature work, report the conflict before changing affected code.

Authentication decisions must come from the agreed design or existing approved configuration:

- Keycloak client configuration and role-to-permission mapping.
- How NPC clients, Pandora and n8n authenticate.
- Ownership of shared Keycloak realm changes.

Do not invent those decisions. If a required decision is absent or ambiguous, ask a focused question and continue work that does not depend on it. Missing external services may limit integration verification; report that limit rather than claiming those checks passed.

## Authentication requirements — 2.4

Provide an explicit server-side authentication setting, **disabled by default**. A fresh installation must work without Keycloak configuration or a running Keycloak instance.

When authentication is disabled:

- Requests use a fixed administrator identity supplied by the application on the server.
- Role and permission checks grant that identity administrator access.
- The frontend reflects the administrator identity and does not require login.
- API calls, SignalR, NPC clients, Pandora and n8n work without credentials.
- Do not require a Keycloak account or provision a persistent user solely to represent this identity.

When authentication is enabled:

- Validate credentials using the agreed Keycloak configuration and the framework's supported authentication mechanisms.
- Apply the agreed permissions to protected API operations and real-time connections.
- Support browser access and each existing machine caller using its agreed authentication method.
- Missing or invalid credentials and insufficient permissions must be rejected on protected operations.
- Keycloak outages and invalid configuration must never switch authentication off or grant the default administrator identity. Startup failure or denied protected requests is acceptable according to existing framework behavior.
- The frontend must reflect server authentication state; hiding controls is not authorization.

Keep the two modes explicit and consistent. Do not add custom token formats, speculative roles or an unrelated authentication redesign. Preserve existing deployment patterns, including any documented use of an authentication proxy.

## Path requirements — 1.9

Support a configurable frontend base path and API path base. Preserve operation at `/` and verify operation at `/ghosts`.

Cover:

- Frontend routing, direct links and page reloads.
- Static assets and API request URLs.
- Authentication redirects and callbacks when authentication is enabled.
- SignalR negotiation, connection URLs and live updates.
- Configured API addresses used by NPC clients, Pandora and n8n.

Use the existing application and proxy conventions. Document whether each setting is applied at build time or startup, and how the development proxy or ingress forwards the prefix. Avoid double prefixes and assumptions that the application is served at `/`.

## Shared environment

Use GHOSTS's existing Aspire stack and development settings. Where available, use `crucible-development` for RangerAI, Player, Keycloak and Postgres, and GraySpace itself in simulated mode for shared exercise-deployment checks.

GHOSTS's GraySpace simulator remains useful for GHOSTS-specific calls. It does not implement GraySpace's deployment routes and is not a substitute for verifying RangerAI's deployment lifecycle.

Keep timeline execution, client reporting and queue behavior intact. Do not add database state unless the feature actually requires it; any schema change is idempotent DDL in `DbInitializer` (GHOSTS has no EF migrations).

## Verification

Add focused tests for the authentication boundary and path behavior. Follow the existing test framework and use the narrowest relevant checks.

Verify the following combinations, using automated tests and local integration checks as appropriate:

| Authentication | Base path | Required behavior |
| --- | --- | --- |
| Disabled/default | `/` | No Keycloak dependency; administrator identity; existing callers work without credentials. |
| Disabled | `/ghosts` | Same permissions; navigation, assets, API calls and live updates work under the prefix. |
| Enabled | `/` | Valid callers work; protected operations reject unauthenticated and unauthorized requests. |
| Enabled | `/ghosts` | Same access rules; sign-in redirects, callbacks, API calls and live updates honor the prefix. |

Also verify:

- An NPC client receives work, executes it and reports its results.
- Results appear in the frontend and a live update is delivered.
- Pandora and n8n can make their required calls in both authentication modes.
- Authentication failures and configuration errors cannot produce the default administrator identity when authentication is enabled.

Run the relevant .NET build/tests for API or client changes. Run `npm test` or `npm run build` for frontend changes. Recheck compliance with repository instructions before building.

Distinguish automated tests, actual integration checks and checks blocked by missing services or credentials. Mocked credentials or test authentication handlers do not prove a real Keycloak login works.

## Documentation and handoff

Update the existing setup documentation with:

- Required services and how to start them.
- Authentication's default-off behavior and administrator identity.
- How to enable Keycloak, configure roles and configure each machine caller.
- How to run at `/` and `/ghosts`, including proxy expectations.
- Exact verification commands and any external prerequisites.

Update `plans/ghosts-shared-range-checklist.md` only for work actually completed and verified. Leave human review, external approval, publication and deferred work unchecked.

Finish with a concise report of changes, commands run and results, remaining blockers, and any required changes outside this repository. Do not claim Fortress checklist items are closed before review.

Use development credentials only and keep secrets out of source control. Do not publish URLs or change model credentials without approval. Do not merge, publish releases or deploy to Fortress. Prepare the code and evidence for review.
