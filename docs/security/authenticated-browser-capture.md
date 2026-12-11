# Authenticated browser capture

Browser capture is an explicit, operator-controlled feature. It does not log in
automatically, evade anti-bot controls, conceal itself, or expose authentication material to
the model.

## Lifecycle

1. An authorized operator starts a session for one engagement and one approved target.
   Starting is authorized through `IEgressAuthorizer` against the current RoE and audited.
2. Only one session may be active per engagement.
3. Only the operator who started the session may capture or stop it.
4. Every captured request is re-authorized through the same egress authorizer used by the
   proxy. A request to any other host/port, or to a target that is no longer in scope, is
   denied and audited.
5. Stopping or revoking ends the session immediately; further captures are rejected.

## Data handling

- Headers, cookies, authorization values, tokens, and PII are redacted before persistence
  using the evidence redaction policy.
- Text bodies are bounded by `BrowserCaptureOptions.MaxBodyBytes`; oversized content is
  marked `[TRUNCATED]` and the result reports `Truncated=true`.
- Non-text content (for example PDFs, binary downloads) is not stored. A marker containing
  the content type, byte count, and SHA-256 is stored instead, and the result reports
  `Omitted=true`.
- The capture result returns only the evidence reference and status flags, never body
  content or credentials.
- The evidence record is linked to the engagement, operator, synthetic browser-capture tool
  id/version, action, and target.

## Stop and revocation

`StopAsync` requires the starter and records a reason. Passing `revoked: true` records a
revocation. There is no background capture after stop.

## Authorization notes

- Capture must be delivered through the controlled proxy; this service authorizes and stores
  observations but does not itself open a browser or network connection.
- Destination changes, redirects, and subresources require their own authorization at the
  proxy. Do not treat a session start as a blanket scope grant.
