# Governance operations UI

The Blazor host exposes the M1 engagement workspace:

- `/engagements` — list drafts and create a Draft engagement, optionally from a template.
- `/engagements/{id}` — lifecycle actions, approved RoE summary, action policy, approval
  queue, RoE drafting, scope check, stop controls, and recent audit records.
- `/engagements/{id}/runtime` — evidence-bound coverage, intents/worker state, asset and
  exploration graphs with anchors, and bounded recent trace excerpts (plus authorized trace
  detail).
- `/templates` — read-only view of non-authorizing template configuration.

## Running locally

Start PostgreSQL and the API first:

```sh
export ConnectionStrings__Trex='Host=localhost;Port=5432;Database=trex;Username=trex;Password=<local-only>'
dotnet run --project src/Trex.Api
```

Then start the web host:

```sh
dotnet run --project src/Trex.Web
```

Configuration in `src/Trex.Web/appsettings.json`:

```json
{
  "TrexApi": { "BaseAddress": "http://localhost:5202/" },
  "Trex": { "TenantId": "default", "WebActorId": "web-operator" }
}
```

## Identity (temporary M1 limitation)

In local Development the UI and API may use `X-Actor-Id` / `X-Tenant-Id` headers. The header
fallback is disabled by default and must be enabled explicitly in Development. This is a
development identity, not
authentication. Any caller can assert an actor until OIDC and RBAC land in #37. Do not expose
the API or UI to an untrusted network. The server still enforces lifecycle, RoE, policy,
scope, stop, self-approval, and audit rules; the header is not a policy bypass.

## Safety behavior in the UI

- The UI is never the authority. Every state change is revalidated by the API and domain.
- Self-approval is hidden in the UI where the requester is known and rejected by the domain
  and API regardless.
- Approved RoE records are displayed read-only. Amendments are new drafts requiring a new
  approval.
- Pause, resume, complete, and abort require a second confirmation click; the current state
  is shown and invalid actions are disabled.
- Stop and global stop are explicit actions with reasons and audit records.
- The UI does not use browser storage, client-side logging, or URLs to carry RoE contents,
  credentials, evidence, or target data. Only engagement ids and a numeric audit limit appear
  in URLs.
- Loading, empty, error, and success states use `role="status"`, `role="alert"`, and
  `aria-live`; tables have captions and column headers; the layout is responsive and keyboard
  focus is visible.

## Verification

`tests/Trex.Api.Tests` drives the real API host against PostgreSQL and covers the full
Draft → PendingApproval → Approved → Running → Paused → Running → Aborted flow, RoE approval,
policy configuration, self-approval rejection, stop/clear, global stop visibility, scope
denial, caller-identity rejection, and template listing.
