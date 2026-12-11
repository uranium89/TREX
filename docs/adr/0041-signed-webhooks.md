# ADR 0041: Signed, replay-resistant webhooks

- Status: Accepted
- Date: 2026-12-11
- Issue: #46

## Context

Customers need event notifications with verifiable authenticity and replay protection,
bounded retries, and tenant-scoped revocation without leaking secrets.

## Decision

- Add tenant `webhook_subscriptions` (URL, secret name, event filters, enabled flag) and `WebhookDispatcher`.
- Delivery headers:
  - `X-Trex-Event-Id` — stable event id (also the idempotency key);
  - `X-Trex-Timestamp` — Unix seconds;
  - `X-Trex-Signature` — `v1=` + HMAC-SHA256(`timestamp.body`) hex.
- `WebhookSignature.Verify` enforces a configurable timestamp tolerance using fixed-time comparison.
- Secrets are looked up per delivery; missing/revoked secrets skip delivery and audit it.
- Retries are capped at 3 with bounded delay; results and failures are audited. Disabled
  subscriptions and non-matching event filters receive nothing.
- Delivery requires `ManageIntegrations`, tenant context, and matching tenant.

## Consequences

- Consumers can verify authenticity and reject old timestamps.
- Stable event ids let consumers deduplicate retries.
- Secret rotation is a subscription/secret-store change; old secrets stop working.
- Payloads should contain minimal event fields and never raw evidence/secrets.

## Verification

- `WebhookDispatcherTests`: signature valid/invalid/replay, signed headers and stable id,
  transient retry, persistent failure audit, disabled/missing-secret skip, authorization.
- Migration history includes `AddWebhookSubscriptions`.
