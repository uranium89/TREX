# ADR 0030: User-controlled authenticated browser capture

- Status: Accepted
- Date: 2026-12-11
- Issue: #54

## Context

Operators sometimes need to capture traffic from an authenticated browser session. This must
remain explicit, scoped, redacted, and auditable; it must not become stealth automation or a
path to leak credentials to the model.

## Decision

- Add `BrowserCaptureSession` and `BrowserCaptureService`:
  - start is authorized by `IEgressAuthorizer` and audited;
  - at most one active session per engagement;
  - only the starter can capture/stop;
  - every request is re-authorized for its host/port (same egress policy as the proxy);
  - stop/revoke immediately rejects further captures.
- Bodies are redacted through `EvidenceCaptureService`; text is bounded with an explicit
  truncation marker; binary content is omitted and replaced by a size/hash marker.
- Capture results expose only the evidence reference and completeness flags; no content,
  cookies, or tokens are returned to the model.
- Persist sessions in `browser_capture_sessions` with optimistic concurrency.
- Add `AddTrexBrowserCapture` composition.

## Consequences

- Capture is opt-in, visible, and bounded in time and scope.
- Redirects/subresources still require proxy authorization; a session is not a scope grant.
- Binary artifacts are not retrievable from this path; a separate artifact workflow can be
  added later.
- Retention/deletion of captured evidence follows #41.

## Verification

- `BrowserCaptureServiceTests`: start/capture/stop audit, redaction, starter-only, target and
  egress denial, stopped-session rejection, binary omission, truncation, and single active
  session.
- `BrowserCaptureSessionStoreTests`: PostgreSQL persistence, active lookup, stop transition,
  and tenant isolation.
