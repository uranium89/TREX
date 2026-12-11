# Evidence redaction and access policy

This document is normative for evidence handling. Redaction is applied **before** evidence
is hashed, encrypted, persisted, or returned by any read path.

## Default redaction rules

- Sensitive JSON keys are replaced with `[REDACTED]` (case-insensitive), including:
  password/passwd/pwd, secret, token/access_token/refresh_token, api_key, authorization,
  cookie/set-cookie, credential, private_key, session_id, email, ssn/social_security,
  credit_card/card_number, date_of_birth/dob, and phone.
- Free-form text and non-JSON bodies additionally redact:
  - bearer tokens, JWTs, GitHub tokens, AWS access keys, and `key=value` secrets;
  - connection-string passwords;
  - email addresses, US SSNs, and Visa/Mastercard/Amex-shaped card numbers.
- Redaction metadata (`Redacted`, `Truncated`) is surfaced on the evidence record; a
  redacted artifact is never presented as untouched or complete.

## False positives

An operator may configure exact `AllowlistedValues` for known false positives. Allowlisted
values are temporarily protected during redaction and restored afterward. This is an
explicit, reviewed exception: do not allowlist real credentials or personal data.

## Irreversibility and raw access

Redaction is irreversible. TREX does not retain the original unredacted body, so there is no
raw copy to recover. `EvidenceAccessLevel.Raw` is therefore an **elevated audit level for
reading stored (already redacted) content**, not a path to originals.

- Redacted reads are allowed for authenticated actors.
- Raw-level reads require the actor id in `EvidenceAccessOptions.RawAccessActorIds`.
- Every read, denial, and integrity failure is written to the audit trail with the actor,
  evidence id, direction, level, and capture status. Evidence content is never written to
  audit or logs.
- Audit failure fails closed: the read is not returned.

## Access revocation

Remove the actor from `RawAccessActorIds` and reload configuration. The next read is denied
and audited. There is no cached raw content.

## Retention and deletion

Retention/legal hold and secure deletion are implemented in #41. Until then, deployed
environments must apply storage retention at the infrastructure layer and must not delete
evidence under investigation. Redaction happens at capture time and cannot be undone by a
retention change.

## Logs, metrics, errors, and previews

- `SensitiveDataRedactor` applies the same secret and personal-data rules to log messages and
  structured attributes.
- Evidence errors use generic messages and never include bodies or key material.
- Metrics must not carry evidence content or secrets as attribute values.
- API/report previews must render from the stored redacted content only.

## Verification

- `EvidenceCaptureServiceTests` covers secret and personal-data redaction, encryption,
  allowlist behavior, and truncation.
- `EvidenceAccessServiceTests` covers redacted/raw authorization, audit, and denial.
- `SensitiveDataRedactorTests` covers PII redaction in logs.
