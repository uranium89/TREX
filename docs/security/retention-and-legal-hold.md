# Retention and legal hold

## Defaults

| Data | Default retention |
|------|-------------------|
| Evidence | 365 days after capture |
| Findings | 730 days after creation |
| Completed/aborted engagements | 2555 days after creation |

Tenants may change these values; each policy is validated (1–36500 days), stored in
`retention_policies`, and audited. Setting a policy does not retroactively hold or delete
anything; the next expiry run applies it.

## Expiry runs

`RetentionService.RunAsync` is idempotent and intended to be invoked by an external
scheduler. It:

1. loads the tenant policy/defaults and active legal holds;
2. skips the entire tenant if a tenant-wide hold is active (audited);
3. excludes engagements under an engagement hold;
4. deletes expired evidence records, finding links/retests, findings, and completed/aborted
   engagements;
5. audits counts, holds, and the run timestamp.

A second run with the same data deletes nothing.

## Legal holds

- Tenant-wide holds block all tenant expiry.
- Engagement holds block only that engagement.
- Holds record reason, placer, timestamp, and release actor/timestamp.
- Releasing a hold re-enables expiry on the next run.

## Audit retention

Audit entries are append-only and hash-chained. TREX does not currently delete them because
deletion would break chain verification; retain/archive audit data according to the
deployment's compliance requirements. A future archival path must preserve verifiable
segments.

## Crypto-shredding and blobs

Evidence bodies are content-addressed and shared by hash. Expiring evidence records does not
immediately delete shared blobs; a separate blob garbage-collection pass should remove
unreferenced blobs after the retention boundary. Deleting a wrapping key is irreversible and
is only performed through the KMS/secret-store runbook.

## Safety

Do not delete data under active investigation or legal hold. Obtain legal review for
jurisdiction-specific retention requirements.
