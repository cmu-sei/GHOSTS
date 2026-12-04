# CLAUDE.md

## Working Rules

- Think before coding. State assumptions. Ask when blocked.
- Prefer the smallest correct change.
- Make surgical edits. Do not refactor adjacent code.
- Match existing style.
- Every changed line must trace to the task.
- Define verification before implementation.
- For bugs: Reproduce first, then fix, then verify.
- For multi-file changes: Plan first, then implement.
- Do not add features, abstractions, configurability, or speculative error handling unless asked.
- Do not delete unrelated dead code. Mention it instead.
- Rverify that you followed ALL of the CLAUDE.md rules before build.

## Architecture Invariants

- Timelines are the core execution model: `Timeline -> TimeLineHandlers -> TimeLineEvents`.
- New client behavior usually means adding/extending a handler in `Ghosts.Domain`.
- New handlers must be registered in `HandlerType`.
- API/server state lives in PostgreSQL. EnsureCreated builds a new database; changes to an existing one are idempotent DDL (`CREATE TABLE IF NOT EXISTS`, `ADD COLUMN IF NOT EXISTS`) in `DbInitializer`. There are no EF migrations.
- Clients report execution results back through the reporting/queue path.
- SignalR is used for real-time client/server communication.
- `Authorization:Mode` is `None` (default: every caller is an administrator, named by an auth proxy's `X-Forwarded-User`), `Local` (GHOSTS's own users) or `Keycloak`. Every endpoint needs a caller unless it is `[AllowAnonymous]`; NPC client endpoints and `ClientHub` stay open. Every new action names what it needs: `[Permission(...)]` (app-wide, mapped from roles in `Infrastructure/Auth/Permissions.cs`), `[ScenarioAccess(...)]`/`[ExecutionAccess(...)]` (memberships), or `[SignedIn]`; a test fails otherwise. Apps use API keys (`Authorization:ApiKeys`). See `docs/core/authentication.md`.

## Development
- Simplicity, concision, and readability matter much more than flexibility, abstractions, hypothetical reuse, etc.
- If something is unclear or confusing, stop and ask questions. Never assume.

## Verification

Before finishing:
- Run the narrowest relevant build/test command.
- For API changes: Run relevant .NET build/tests.
- For frontend changes: Run `npm test` or `npm run build`.
- For schema changes: Add idempotent DDL in `DbInitializer`, matching what EnsureCreated builds from the model.
- Report exactly what was run and what passed or failed.
