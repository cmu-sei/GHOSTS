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

## Pull Requests

Maintainers review every PR by hand. These rules apply to people and to AI agents acting for them.

- Open a PR only when the person you are working for asked for one in this repository. Do not open PRs on your own initiative.
- At most 3 open PRs per contributor. A PR opened beyond that is closed automatically; get one merged or closed first.
- At most 30 changed files per PR, at any point. A larger one is closed automatically. For a large change, open an issue and get a maintainer's agreement first.
- Maintainers (write access) and bots are exempt from both limits.
- Do not open PRs in bulk, such as one per finding from a scan. Open one issue that lists the findings and wait for a maintainer to reply.
- Before opening a PR: build, run the tests, and have the diff reviewed by a person or by a different model than the one that wrote it. Fix what the review finds.
- After opening a PR: if Copilot raises issues on it, fix each one or reply saying why it doesn't apply, and resolve the thread. Maintainers won't look at the PR until all are resolved.
- In the description, say which AI tools were used, what was tested and what was not.
- Follow `CONTRIBUTING.md`.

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
