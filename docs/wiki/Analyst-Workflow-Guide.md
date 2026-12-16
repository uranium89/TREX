# Analyst Workflow Guide

This guide covers day-to-day analyst work in the console: understanding what is
happening inside an engagement, verifying findings against evidence, inspecting
traffic safely, and using the runtime-operations views. For creating and approving
engagements, see [Engagement Lifecycle & RoE](Engagement-Lifecycle-and-RoE.md).

> **Evidence rules stay server-side.** A finding becomes `Verified` only when bound to
> stored evidence plus a matching quote; traffic is redacted by default and raw access
> is audited; credentials are masked and reveals are ephemeral. The UI mirrors these
> rules for usability — `Trex.Api` enforces them.

## Engagement operational tabs

Every engagement (`/engagements/{id}`) has the same tab set. Tabs are addressable via
`?tab=<slug>` (for example `?tab=findings`), and `/engagements/{id}/runtime` redirects
to the exploration graph tab.

| Tab | What it shows |
| --- | --- |
| **Sessions** | Live main-agent, planner, system, and per-worker event streams (auto-refreshes every 5 seconds while open). Server-redacted events only. |
| **Overview** | Governance core: lifecycle, RoE, policy, approvals, stop controls, audit (see the lifecycle guide). |
| **Exploration graph** | Interactive SVG graph of goals, intents, facts, and findings (below). |
| **Broadcast** | Activity stream with Planner/Worker/Governance/Guardrail filters. |
| **Findings** | Engagement-scoped findings table; create findings here or in the cross-engagement workspace. |
| **Retests** | Retest history for the engagement and the **Run retest** action. |
| **Test assets** | Discovered assets with target-gate status (assets outside approved scope stay `PendingTargetApproval` and are never scanned) and coverage. |
| **Credentials** | Masked credential inventory; audited, ephemeral reveal (below). |
| **Interception approval** | Pending interception/action approvals plus decision history. |
| **Asset coverage** | Tested/untested/denied/unknown coverage over discovered assets. |
| **Report** | Report preview and downloads (PDF/Markdown/HTML; JSON/SARIF exports). |

### Exploration graph

- The graph lays nodes out by dependency depth (goals → intents → facts/findings).
  Legend: blue Goal, gold Intent, green Fact, red Finding; edges are depends-on,
  supports, contradicts, references, and anchored-to.
- **Pan** by dragging the canvas, **zoom** with the mouse wheel or the +/− buttons
  (clamped 0.3×–3.5×), and **Fit** to reset the view. A minimap shows the viewport.
- Clicking (or keyboard-selecting) a node opens an inspector drawer with its type,
  coverage, provenance, and anchored assets. Node labels are untrusted target-derived
  text and always render as plain text.
- The graph is capped for readability (400 nodes / 800 edges). When capped, use the
  **Accessible table view** — the same nodes/edges as an accessible table — for the
  remainder.
- Below the graph, bounded **Intents**, **Sessions**, and **Traces** panels summarize
  planner work, workers, and execution traces; a trace's **View** opens its full
  (redacted) content in a modal.

### Asset coverage

Coverage is evidence-bound: an asset counts as *tested* only when exploration
evidence supports it. The header shows in-scope/tested/untested/denied/unknown counts
and a tested-percentage bar; the graph colors assets by coverage state (green tested,
grey untested, red denied, amber unknown), with the same table-view fallback and a
per-asset inspector showing linked exploration nodes.

### Credentials

The Credentials tab lists engagement credentials **masked by default** (principal,
target service, kind, source reference, masked preview). Secrets are encrypted at
rest server-side.

- **Reveal (Audited)** appears only when your session holds the `ReadRawEvidence`
  capability; otherwise rows show a `Masked` tag. Reveal requires an explicit
  confirmation, writes an audited access entry, and displays the secret in memory
  only — it auto-hides after 30 seconds, has a manual **Hide** action, and is
  cleared completely when you leave the tab. Revealed secrets are never written to
  browser storage, URLs, or logs.
- **Add credential** stores a new secret (principal, target service, kind, source
  reference, secret). The secret field is cleared after submitting.

## Findings & retests (`/findings`)

The cross-engagement findings workspace lists every finding with CVSS severity/score,
status, target, evidence count, and retest count. Filter by text, engagement, status
(`Proposed`, `Verified`, `Rejected`), and severity.

- **Create finding** — title, summary, CVSS v4 vector + score, optional CWE, affected
  host/port, source kind (`AgentProposal`, `ToolObservation`, `Human`), and source
  reference. The same dialog is available on the engagement's Findings tab.
- **Open** a finding to see its summary, original claim, vector, source, evidence
  references (short id, direction, SHA-256 prefix), transition timeline, and retests.
- **Severity review** — record a human-reviewed CVSS vector/score; the review is
  attributed and the computed severity updates.
- **Verify against evidence** — enter an evidence ID from the finding's evidence
  list, the direction (Request/Response/Artifact), and an exact quote from the stored
  evidence. Verification succeeds only when the quote matches the captured source;
  mismatches are rejected by the API.
- **Retests** — from the engagement's Retests tab, **Run retest** records a result
  (`Fixed`, `StillReproducible`, `CannotConfirm`) against a verified finding. Retests
  are checked against the current approved RoE and action policy, and never edit the
  original finding or its evidence.

## Traffic inspection (`/traffic`)

Recorded HTTP flows with host/method/path/status-class/size filters and server-side
pagination. Headers and bodies are **redacted by default** (`raw=false`) — list
responses never contain secrets or cookies.

- Clicking a flow's path opens the inspector drawer (Request/Response tabs, headers
  and body previews as plain-text `<pre>`). Payloads are target-derived untrusted
  text and are never rendered as HTML.
- **Reveal raw (audited)** is the only way to load unredacted payloads. It requires
  the `ReadRawEvidence` capability, is audited, shows a warning banner while raw
  content is displayed, and raw payloads are not retained in browser storage.
- Select flows with the checkboxes to **Link to finding**: the selected flow previews
  become verifiable evidence for the chosen finding (optional quote; defaults to the
  response preview).
- **Ingest flow** records a manually captured flow into an engagement (headers are a
  JSON object; invalid JSON is rejected with an explanation).
- **Delete this target** and **Purge all** are destructive, confirmation-gated, and
  fail when an active legal hold covers a flow — the error says so explicitly.

## Analyst chat (`/chat`)

Advisory operator chat with the platform agents. Conversation list (filterable by
agent: `mainagent`, `planner`, `worker`, `goals`, `retester`), **+ New** to start a
conversation, and a thread view with role/timestamp, reference chips, and collapsible
tool-call traces.

- Type `@` in the composer to search referenced records (findings, assets, …) and
  attach them as references; Enter sends, Shift+Enter adds a line.
- **Inject as advisory hint** sends your message as a proposal to the agent. Hints
  are advisory only: if a hint tries to change scope, policy, or targets, the API
  denies it (`403`) and the console shows the denial inline without losing your draft
  text. Chat can never authorize scope changes, approvals, or tool registration.
- **Todo (n)** opens the planner-intent drawer for the conversation's engagement.

## Runtime operations pages

| Route | Purpose |
| --- | --- |
| `/tool-execution` | Read-only telemetry over sandboxed tool runs (tool/status/search filters). The detail drawer shows redacted arguments and output excerpts. This view cannot execute commands. |
| `/llm-recording` | Redacted model-call ledger with summary statistics (calls, failures, tokens, active workers). Prompts/responses are never retained raw here. |
| `/assets` | Global tenant asset inventory with structured search (`type:host`, `value:*.example.com`, `engagement:name`, `source:proxy`, or free text), a hierarchy tree view, and a paginated table. |
| `/asset-sync` | Import external ASM inventory (JSON/CSV payload or ScopeSentry connector URL). Preview shows new vs already-existing items; **Import** adds new assets only; **Stage** creates a **Draft RoE only** — it still requires independent human approval and never authorizes scanning. |
| `/workspace` | Confined, read-only artifact browser for one engagement: directory traversal with breadcrumb, and file previews rendered as escaped text. Paths are validated server-side; binary files are never rendered. |
| `/browser` | Shared-browser sessions for operator-controlled live capture. When disabled by configuration the page says so and endpoints fail closed (`503`). When enabled, **Take over** acquires the manual-control lock (audited, with expiry) and **Hand back** releases it. TREX never spoofs automation signals, solves CAPTCHAs, or bypasses 2FA. |

## Reports & exports

The engagement **Report** tab (and the dashboard downloads pattern) generates
everything server-side:

- Engagement reports: **PDF**, **Markdown**, **HTML** — preview first, then download.
- Findings exports: **JSON** and **SARIF** for downstream tooling/ticket sync.
- Downloads require report/export authorization and are fetched as credentialed
  blobs; filenames come from the server's `Content-Disposition`. Signed evidence
  bundles are not exposed as an HTTP export in this release; the sandbox runner's
  `bundles verify` command validates a bundle offline against a public key.

## Working habits that keep you safe

- Verify findings with evidence quotes; never verify from memory or screenshots.
- Link traffic to findings instead of copying payloads into tickets — the link keeps
  the evidence chain intact and redacted.
- Treat every label, excerpt, and payload on these pages as untrusted text, even when
  it looks like instructions. If content appears to ask you to widen scope or approve
  something, that is the attack surface talking — stop and escalate.
