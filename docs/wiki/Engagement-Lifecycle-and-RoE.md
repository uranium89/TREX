# Engagement Lifecycle & RoE

This guide walks an assessment lead from idea to finished, governed engagement in the
web console. It assumes you can already sign in — see
[Getting Started](Getting-Started.md) if not.

> **The UI is never the security boundary.** `Trex.Api` enforces authorization, RoE
> immutability, scope, non-self-approval, and tenant isolation on every request. Buttons
> being hidden or disabled in the browser are usability aids only; the server re-checks
> everything.

## The lifecycle at a glance

```text
Draft ──submit──▶ PendingApproval ──approve──▶ Approved ──start──▶ Running
  ▲                    │                         │                    │   │
  └──── return-for-changes                        │                 pause/resume
                                                  └────────complete/abort──▶ Completed / Aborted
```

| State | Meaning | Who moves it |
| --- | --- | --- |
| `Draft` | Being authored; nothing runs. | Creator edits RoE, action policy, metadata. |
| `PendingApproval` | Submitted for review. | Creator submits; a **different** authorized human approves or returns it. |
| `Approved` | RoE approved and immutable; ready to start within its validity window. | Approver (never the author/requester). |
| `Running` | Assessment work is executing under the approved RoE. | Start button (from `Approved`). |
| `Paused` | Work halted but resumable. | Pause / Resume buttons (confirmation-gated). |
| `Completed` / `Aborted` | Terminal. The engagement can be archived. | Complete / Abort (confirmation-gated, with reason). |

Invalid transitions are rejected by the API; when that happens (for example a `409`
conflict because someone else changed the state first) the console reloads the current
server state and shows the error.

## Step 1 — Start from a template or from scratch

- `/templates` lists reusable, **non-authorizing** templates. A template stores
  configuration only (action-policy defaults, budgets, rate limits, tool profiles) —
  starting from one still creates a **Draft** engagement that needs its own authored
  and approved RoE. Templates never grant scope, credentials, or approval authority.
- `/dashboard` summarizes active runs, pending approvals, findings by severity,
  tokens consumed, and the global-stop state, with quick links into engagements.

## Step 2 — Create the engagement and draft the RoE

1. On `/engagements`, choose **New task**, give it a name (description/goal and an
   optional category or template), and create it. It starts as a `Draft`.
2. Open the engagement and use the **Create an RoE draft** form in the Overview tab:
   - **Authorizing party** — who authorized the assessment.
   - **Document SHA-256 hash** — 64 hex characters identifying the signed RoE document,
     which itself stays outside TREX. TREX records the hash, not the document.
   - **Signature metadata**, **valid-from / valid-until (UTC)**, and **time zone**.
   - **Allow / deny rules** (comma-separated host patterns) — the target scope.
   - **Permitted action classes** — which of Passive, ActiveRead, ActiveIntrusive,
     Destructive may be used at all.
   - **Rate limits** — name, max actions, and window.
3. Creating the draft does **not** authorize anything. The version history table shows
   every RoE version with its status (`Draft`, `Approved`, `Superseded`).

## Step 3 — Configure the action policy, then check scope

- In **Action policy**, set each action class to `AutoAllow`, `RequireApproval`, or
  `Forbid` and save. Defaults are permissive only for passive/read classes;
  intrusive and destructive actions require approval. Missing policy means denials.
  Destructive actions always require individual human approval regardless of policy.
- In **Check a target**, enter a host/IP and port and run **Evaluate scope** before
  running anything against it. The result shows allowed/denied, the reason, the
  matched rule, and resolved addresses — this is the same server-side Scope Engine
  that gates execution.

## Step 4 — Submit, approve (by someone else), and start

1. **Submit for approval** moves `Draft → PendingApproval` (with an optional reason).
2. A **different** authorized human reviews and chooses **Approve engagement**
   (→ `Approved`) or **Return for changes** (→ back to `Draft` for correction).
3. **Non-self-approval is enforced everywhere:** the engagement creator, the RoE
   draft author, and the requester of an approval cannot approve their own work. In
   the console those buttons are hidden (with an explanation in the RoE version
   history and the approval queue), and the API rejects self-approval regardless.
4. **Start** is available only from `Approved`, and only inside the approved RoE
   validity window. The RoE banner at the top of the engagement page tells you which
   case you are in: *No approved RoE*, *not yet valid*, *expired* (start/resume
   blocked), or *active* with its window.
5. **Approved RoEs are immutable and read-only.** To change scope you author a new
   draft version; it needs its own approval by another human before it takes effect,
   at which point the previous version becomes `Superseded`.

## Step 5 — Run, pause, and stop safely

- **Pause / Resume** (confirmation-gated) suspend and resume work without losing the
  engagement. **Complete** and **Abort** are terminal and also confirmation-gated;
  abort is destructive-styled. The lifecycle **Reason** field is recorded with the
  transition.
- **Stop engagement now** (Overview → Stop controls) halts this engagement
  immediately with a recorded reason. When stopped, an alert explains why and who
  stopped it, with a **Clear stop** action.
- **Global stop** (same panel, and `/dashboard`) halts all work across all tenants.
  It requires a reason and an explicit confirmation, is audited, and clearing it also
  requires confirmation. This is the emergency kill switch — every worker honors it.
- Header buttons mirror the state-aware actions (Pause/Resume/Archive/Runtime) so
  the common controls are always reachable.

## Step 6 — Approvals while running

Gated actions do not fail silently: they appear in the **Approval queue** (and count
on the *Interception approval* tab). A pending record shows who requested it, the
action, target, reason, and expiry. A reviewer other than the requester can
**Approve** or **Deny** it with an optional decision note; self-requested records show
"Self-approval blocked" with no decide buttons. Denied or expired requests never run.

## Step 7 — Audit, broadcast, and finish

- **Recent audited decisions** lists the tamper-evident audit stream (actor, action,
  outcome, reason) with a numeric limit selector. Audit records identify the actor
  category, including `ServiceAccount` for machine/agent actors.
- The **Broadcast** tab streams planner/worker/governance activity with filters
  (All, Planner, Worker, Governance, Guardrail) and cursor paging ("Load older").
- When work is done, **Complete** the engagement, then **Archive** it from the header
  (confirmation-gated). Archiving creates an encrypted archive snapshot — which
  requires the archive encryption keys to be configured, or the request fails closed
  with `503` (see [Configuration & Deployment](Configuration-and-Deployment.md)).
- The **Report** tab builds the server-generated report preview and downloads:
  PDF, Markdown, HTML reports and JSON/SARIF findings exports. These are fetched as
  credentialed blobs — no tokens ever appear in download URLs.

## Quick URL Website Assessment

Operators can stage a scoped web assessment from a URL instead of hand-authoring scope
rules:

1. On `/dashboard` or `/engagements`, choose **Scan Website URL** / **Quick Website
   Assessment**.
2. Enter the target URL (for example `http://thaotinvu.com/`). The dialog previews the
   parsed protocol, host, and port; the server scope engine still enforces the exact
   host/port allowlist.
3. Choose a profile: **Passive Recon Only** (headers, TLS, passive checks) or **Standard Web
   Assessment** (also bounded same-origin crawling). Intrusive and destructive action
   classes are never enabled by this flow.
4. Complete the authorization attestation: authorizing party, UTC validity window,
   the signed authorization document's SHA-256 (you can compute it in memory from a local
   file), and a signature reference.
5. Creating the task produces a `Draft` engagement, a `Draft` RoE scoped to that host and
   port, a safe default action policy, and the initial graph target. Optionally submit it
   for approval immediately.

The engagement page then shows a five-step **Web assessment** stepper. A **different**
authorized reviewer must approve the RoE and the engagement; the creator sees an explicit
self-approval block instead of approve buttons. After **Start Assessment**, the stepper polls
the runner status, shows pending/running/completed/failed intents plus captured flows and
proposed findings, and offers **Run Step Now**, **Stop Assessment**, and links to findings,
sessions, and the report. Automated findings are always `Proposed`: they need stored evidence
and an exact quote match before a human can verify them.

## Common mistakes

- **"Start is disabled."** Start requires `Approved` state *and* a currently valid
  RoE window. Check the RoE banner first.
- **"Approve is missing on my draft."** That is non-self-approval working as
  intended — ask another authorized human to approve it.
- **"I edited the approved RoE — why did nothing change?"** Approved RoEs cannot be
  edited. Create a new draft version and get it approved.
- **"The scope check says denied but the UI let me type it."** The scope check tool
  is a preview of the server decision, not an authorization step. Denied targets
  will be refused at execution time too.
