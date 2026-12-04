# GHOSTS shared range checklist

Get GHOSTS running reliably in the shared development environment, with working client execution, reporting and live updates. Add configurable Keycloak authentication, support deployment under `/ghosts`, and prepare for Kubernetes deployment once Fortress's requirements are settled.

**Owner:** Dustin

**Sprint:** December 3–4, 2026

**Review:** John, against the Target 1 checklist

Authentication must default to **off**. With authentication off, the effective user is an administrator and existing integrations work without credentials.

The companion [Claude implementation prompt](ghosts-shared-range-claude-prompt.md) covers the implementation and verification work.

## Before coding

- [ ] Start the GHOSTS Aspire stack and confirm the frontend, API and client execution work.
- [ ] List the services GHOSTS needs, including ports, storage and connections to other applications.
- [ ] Agree with Ryan on Keycloak roles and how NPC clients, Pandora and n8n authenticate when authentication is enabled.
- [ ] Assign ownership of shared Keycloak configuration changes.
- [ ] Confirm the sprint scope alongside the separate RangerAI deployment task (4.3), accounting for the December freeze rule.

## Get GHOSTS working in the shared environment

- [ ] Configure GHOSTS to run alongside RangerAI and GraySpace using development settings.
- [ ] Verify that an NPC client receives work, executes it and reports results.
- [ ] Verify that the frontend shows execution results and receives live updates.
- [ ] Verify the required Pandora and n8n API calls.
- [ ] Document how to start GHOSTS and connect its clients.

## Add Keycloak support — 2.4

- [ ] Add a server-side authentication setting that defaults to **off**.
- [ ] With authentication off, use a fixed administrator identity throughout the API and frontend. Require no login or Keycloak connection.
- [ ] With authentication on, validate Keycloak credentials and enforce the agreed roles.
- [ ] Verify NPC clients, Pandora, n8n and SignalR work in both modes.
- [ ] Verify missing or invalid credentials, insufficient permissions and Keycloak failures cannot grant administrator access when authentication is enabled.
- [ ] Document how to enable authentication and configure users, roles and machine callers.
- [ ] `Local` mode (GHOSTS's own users), with a users page for administrators. See [the auth design](ghosts-auth-design.md).

## Support /ghosts — 1.9, if time allows

- [x] Make the frontend and API base paths configurable.
- [x] Run GHOSTS under `/ghosts` in the development environment (crucible-development: `Launch__GhostsPathBase=/ghosts`).
- [x] Verify direct links, page reloads, static assets, API calls and sign-in redirects.
- [x] Verify SignalR live updates and machine callers use the configured address (NPC client report-in and both client hub paths under `/ghosts`, with Keycloak on; Pandora, n8n and MCP by configuration, see docs/core/api.md).

## Before closing the sprint

- [ ] Run the relevant .NET build and tests. Run `npm test` or `npm run build` for frontend changes.
- [ ] Record the commands, results and integration checks in the pull requests.
- [ ] Have John review the changes against the acceptance checks.
- [ ] Record unfinished work, blockers and owners.

## Prepare Kubernetes deployment afterward — 1.4 and 6.1

- [ ] Get Fortress's container-image requirements from Ryan and Andrew.
- [ ] Confirm the namespace supports GHOSTS's container, storage and networking requirements.
- [ ] Get the deployment design approved before implementation.
- [ ] Build the required images and manifests, with development and Fortress overlays. Leave Fortress-only values as placeholders.
- [ ] Deploy the development overlay and have another person verify the setup using the repository instructions.

## Throughout the work

- [ ] Use development credentials only. Keep credentials out of source control.
- [ ] Get approval before publishing URLs or changing model credentials.
- [ ] Keep sprint work off Fortress and its GraySpace instance. Deliver changes through reviewed pull requests and released versions.

Per-exercise GraySpace deployments **(4.3)** belong to the separate RangerAI task. GHOSTS As Run recording **(6.5)** remains follow-up work.
