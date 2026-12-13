import { useState } from 'react';

import { Button, Card, Input, Select, Space, Table, Typography } from 'antd';
import type { ColumnsType } from 'antd/es/table';

import type { AuditEntry } from '../../api/types';
import ConfirmActionModal from '../common/ConfirmActionModal';
import StatusBadge from '../common/StatusBadge';
import { formatUtc } from '../../lib/format';

const { Paragraph, Text } = Typography;

const AUDIT_LIMITS = [10, 20, 50, 100];

interface StopAndAuditPanelProps {
  audits: AuditEntry[];
  auditLimit: number;
  busy: boolean;
  onAuditLimitChange(limit: number): void;
  onStopEngagement(reason: string): Promise<void>;
  onStopGlobal(reason: string): Promise<void>;
  onClearGlobalStop(): Promise<void>;
}

/**
 * Engagement stop controls, global stop controls, and the bounded audit log.
 * Global stop changes require second-step confirmation; the audit limit is
 * the only non-identifier value allowed in the page URL.
 */
export default function StopAndAuditPanel({
  audits,
  auditLimit,
  busy,
  onAuditLimitChange,
  onStopEngagement,
  onStopGlobal,
  onClearGlobalStop
}: StopAndAuditPanelProps) {
  const [stopReason, setStopReason] = useState('Operator stop.');
  const [globalStopReason, setGlobalStopReason] = useState('Platform incident.');
  const [confirmGlobalStop, setConfirmGlobalStop] = useState(false);
  const [confirmClearGlobalStop, setConfirmClearGlobalStop] = useState(false);

  const auditColumns: ColumnsType<AuditEntry> = [
    {
      title: 'Time (UTC)',
      dataIndex: 'occurredAtUtc',
      key: 'occurredAtUtc',
      render: (value: string) => formatUtc(value)
    },
    {
      title: 'Actor',
      key: 'actor',
      render: (_value: unknown, entry) =>
        `${entry.actorId} (${entry.actorCategory})`
    },
    { title: 'Action', dataIndex: 'action', key: 'action' },
    {
      title: 'Outcome',
      dataIndex: 'outcome',
      key: 'outcome',
      render: (value: string) => <StatusBadge status={value} />
    },
    {
      title: 'Reason',
      dataIndex: 'reason',
      key: 'reason',
      render: (value: string | null) => value ?? '—'
    }
  ];

  return (
    <Space orientation="vertical" size="large" style={{ width: '100%' }}>
      <Card title="Stop controls" aria-label="Stop controls">
        <Space orientation="vertical" size="middle" style={{ width: '100%' }}>
          <div>
            <label htmlFor="stop-reason">Engagement stop reason</label>
            <Input
              id="stop-reason"
              aria-label="Stop reason"
              value={stopReason}
              onChange={(event) => setStopReason(event.target.value)}
              maxLength={1000}
              placeholder="Stop reason"
            />
          </div>
          <Space wrap>
            <Button
              danger
              type="primary"
              disabled={busy}
              onClick={() => void onStopEngagement(stopReason)}
            >
              Stop engagement now
            </Button>
          </Space>
          <div>
            <label htmlFor="global-stop-reason">Global stop reason</label>
            <Input
              id="global-stop-reason"
              value={globalStopReason}
              onChange={(event) => setGlobalStopReason(event.target.value)}
              maxLength={1000}
            />
          </div>
          <Space wrap>
            <Button
              danger
              disabled={busy}
              onClick={() => setConfirmGlobalStop(true)}
            >
              Stop all work
            </Button>
            <Button disabled={busy} onClick={() => setConfirmClearGlobalStop(true)}>
              Clear global stop
            </Button>
          </Space>
          <Paragraph type="secondary" style={{ fontSize: 12 }}>
            A global stop halts all tenants and engagements.
          </Paragraph>
        </Space>
      </Card>

      <Card
        title="Recent audited decisions"
        aria-label="Recent audited decisions"
        extra={
          <Space>
            <Text>Limit</Text>
            <Select
              aria-label="Audit limit"
              value={auditLimit}
              onChange={onAuditLimitChange}
              options={AUDIT_LIMITS.map((limit) => ({
                value: limit,
                label: String(limit)
              }))}
              style={{ width: 90 }}
            />
          </Space>
        }
      >
        <Paragraph type="secondary">Newest audit records first</Paragraph>
        {audits.length === 0 ? (
          <Text type="secondary">No audit records yet.</Text>
        ) : (
          <Table<AuditEntry>
            rowKey="sequence"
            aria-label="Newest audit records first"
            size="small"
            pagination={false}
            columns={auditColumns}
            dataSource={audits}
          />
        )}
      </Card>

      <ConfirmActionModal
        open={confirmGlobalStop}
        title="Activate global stop?"
        description={`All running work across all tenants will halt. Reason: ${globalStopReason}`}
        confirmLabel="Stop all work"
        destructive
        busy={busy}
        onConfirm={async () => {
          await onStopGlobal(globalStopReason);
        }}
        onCancel={() => setConfirmGlobalStop(false)}
      />
      <ConfirmActionModal
        open={confirmClearGlobalStop}
        title="Clear global stop?"
        description="Clearing global stop allows approved engagements to resume when restarted by an operator."
        confirmLabel="Clear global stop"
        busy={busy}
        onConfirm={async () => {
          await onClearGlobalStop();
        }}
        onCancel={() => setConfirmClearGlobalStop(false)}
      />
    </Space>
  );
}
