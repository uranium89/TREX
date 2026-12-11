-- Optional PostgreSQL row-level security for deployments that enable it after setting the
-- session tenant on every connection. Not applied by default; EF tenant filters are the
-- baseline. When trex.tenant_id is unset, current_setting(..., true) is NULL and every
-- policy denies access (fail closed).
--
-- The application must run, per transaction/connection:
--   SELECT set_config('trex.tenant_id', '<tenant>', true);
-- and MUST NOT use a superuser/BYPASSRLS role for application traffic.

ALTER TABLE engagements ENABLE ROW LEVEL SECURITY;
ALTER TABLE rules_of_engagement ENABLE ROW LEVEL SECURITY;
ALTER TABLE action_policies ENABLE ROW LEVEL SECURITY;
ALTER TABLE approval_requests ENABLE ROW LEVEL SECURITY;
ALTER TABLE audit_entries ENABLE ROW LEVEL SECURITY;
ALTER TABLE evidence_records ENABLE ROW LEVEL SECURITY;
ALTER TABLE evidence_blobs ENABLE ROW LEVEL SECURITY;
ALTER TABLE findings ENABLE ROW LEVEL SECURITY;
ALTER TABLE finding_evidence ENABLE ROW LEVEL SECURITY;
ALTER TABLE finding_retests ENABLE ROW LEVEL SECURITY;

CREATE POLICY tenant_isolation_engagements ON engagements
    USING (tenant_id = current_setting('trex.tenant_id', true))
    WITH CHECK (tenant_id = current_setting('trex.tenant_id', true));
CREATE POLICY tenant_isolation_roe ON rules_of_engagement
    USING (tenant_id = current_setting('trex.tenant_id', true))
    WITH CHECK (tenant_id = current_setting('trex.tenant_id', true));
CREATE POLICY tenant_isolation_policies ON action_policies
    USING (tenant_id = current_setting('trex.tenant_id', true))
    WITH CHECK (tenant_id = current_setting('trex.tenant_id', true));
CREATE POLICY tenant_isolation_approvals ON approval_requests
    USING (tenant_id = current_setting('trex.tenant_id', true))
    WITH CHECK (tenant_id = current_setting('trex.tenant_id', true));
CREATE POLICY tenant_isolation_audit ON audit_entries
    USING (tenant_id = current_setting('trex.tenant_id', true))
    WITH CHECK (tenant_id = current_setting('trex.tenant_id', true));
CREATE POLICY tenant_isolation_evidence ON evidence_records
    USING (tenant_id = current_setting('trex.tenant_id', true))
    WITH CHECK (tenant_id = current_setting('trex.tenant_id', true));
CREATE POLICY tenant_isolation_evidence_blobs ON evidence_blobs
    USING (tenant_id = current_setting('trex.tenant_id', true))
    WITH CHECK (tenant_id = current_setting('trex.tenant_id', true));
CREATE POLICY tenant_isolation_findings ON findings
    USING (tenant_id = current_setting('trex.tenant_id', true))
    WITH CHECK (tenant_id = current_setting('trex.tenant_id', true));
CREATE POLICY tenant_isolation_finding_evidence ON finding_evidence
    USING (tenant_id = current_setting('trex.tenant_id', true))
    WITH CHECK (tenant_id = current_setting('trex.tenant_id', true));
CREATE POLICY tenant_isolation_finding_retests ON finding_retests
    USING (tenant_id = current_setting('trex.tenant_id', true))
    WITH CHECK (tenant_id = current_setting('trex.tenant_id', true));
