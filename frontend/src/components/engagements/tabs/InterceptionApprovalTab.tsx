import { useCallback, useEffect, useState } from 'react';

import {
  Alert,
  App,
  Button,
  Card,
  Input,
  Space,
  Table,
  Tag,
  Typography
} from 'antd';

import {
  approveApproval,
  denyApproval,
  getApprovalHistory,
  getEngagement
} from '../../../api/governance';
import type { ApprovalSummary } from '../../../api/types';
import { useAuth } from '../../../auth/AuthContext';
import PageSkeleton from '../../common/PageSkeleton';
import StatusBadge from '../../common/StatusBadge';
import { formatUtc } from '../../../lib/format';

const { Text } = Typography;

interface InterceptionApprovalTabProps {
  engagementId: string;
  onChanged?: () => void | Promise<void>;
}

/** Pending interception approvals (self-approval blocked) plus decision history. */
export default function InterceptionApprovalTab({
  engagementId,
  onChanged
}: InterceptionApprovalTabProps) {
  const { session } = useAuth();
  const { message } = App.useApp();
  const [pending, setPending] = useState<ApprovalSummary[]>([]);
  const [history, setHistory] = useState<ApprovalSummary[]>([]);
  const [loading, setLoading] = useState(true);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [actionError, setActionError] = useState<string | null>(null);
  const [decisionReason, setDecisionReason] = useState('');

  const load = useCallback(
    async (signal?: AbortSignal) => {
      setLoading(true);
      setError(null);
      try {
        const [detail, loadedHistory] = await Promise.all([
          getEngagement(engagementId, signal),
          getApprovalHistory(engagementId, signal)
        ]);
        if (!signal?.aborted) {
          setPending(detail.pendingApprovals);
          setHistory(loadedHistory);
        }
      } catch (caught) {
        if (!signal?.aborted) {
          setError(
            caught instanceof Error ? caught.message : 'Approvals could not be loaded.'
          );
        }
      } finally {
        if (!signal?.aborted) {
          setLoading(false);
        }
      }
    },
    [engagementId]
  );

  useEffect(() => {
    const controller = new AbortController();
    void load(controller.signal);
    return () => controller.abort();
  }, [load]);

  async function decide(approvalId: string, approve: boolean): Promise<void> {
    setBusy(true);
    setActionError(null);
    try {
      if (approve) {
        await approveApproval(approvalId, decisionReason || undefined);
      } else {
        await denyApproval(approvalId, decisionReason || undefined);
      }

      message.success(approve ? 'Approval recorded.' : 'Approval denied.');
      await load();
      await onChanged?.();
    } catch (caught) {
      setActionError(
        caught instanceof Error ? caught.message : 'The decision could not be recorded.'
      );
    } finally {
      setBusy(false);
    }
  }

  const pendingColumns = [
    {
      title: 'Requested by',
      dataIndex: 'requestedBy',
      key: 'requestedBy'
    },
    {
      title: 'Action',
      key: 'action',
      render: (_value: unknown, approval: ApprovalSummary) =>
        `${approval.actionClass} / ${approval.actionName}`
    },
    {
      title: 'Target',
      key: 'target',
      render: (_value: unknown, approval: ApprovalSummary) =>
        `${approval.targetHost}:${approval.targetPort}`
    },
    {
      title: 'Reason',
      dataIndex: 'requestReason',
      key: 'requestReason'
    },
    {
      title: 'Expires (UTC)',
      dataIndex: 'expiresAtUtc',
      key: 'expiresAtUtc',
      render: (value: string) => formatUtc(value)
    },
    {
      title: 'Decision',
      key: 'decision',
      render: (_value: unknown, approval: ApprovalSummary) => {
        if (session !== null && approval.requestedBy === session.subject) {
          return <Tag>Self-approval blocked</Tag>;
        }

        return (
          <Space>
            <Button
              size="small"
              disabled={busy}
              onClick={() => void decide(approval.id, true)}
            >
              Allow
            </Button>
            <Button
              danger
              size="small"
              disabled={busy}
              onClick={() => void decide(approval.id, false)}
            >
              Deny
            </Button>
          </Space>
        );
      }
    }
  ];

  const historyColumns = [
    {
      title: 'Action',
      key: 'action',
      render: (_value: unknown, approval: ApprovalSummary) =>
        `${approval.actionClass} / ${approval.actionName}`
    },
    {
      title: 'Target',
      key: 'target',
      render: (_value: unknown, approval: ApprovalSummary) =>
        `${approval.targetHost}:${approval.targetPort}`
    },
    {
      title: 'Status',
      dataIndex: 'status',
      key: 'status',
      render: (value: string) => <StatusBadge status={value} />
    },
    {
      title: 'Decided by',
      dataIndex: 'decidedBy',
      key: 'decidedBy',
      render: (value: string | null) => value ?? '—'
    },
    {
      title: 'Decided (UTC)',
      dataIndex: 'decidedAtUtc',
      key: 'decidedAtUtc',
      render: (value: string | null) => (value ? formatUtc(value) : '—')
    },
    {
      title: 'Note',
      dataIndex: 'decisionReason',
      key: 'decisionReason',
      render: (value: string | null) => value ?? '—'
    }
  ];

  if (loading) {
    return <PageSkeleton rows={4} label="Loading approvals…" />;
  }

  if (error !== null) {
    return <Alert type="error" showIcon role="alert" title={error} />;
  }

  return (
    <Space orientation="vertical" size="large" style={{ width: '100%' }}>
      <Space style={{ display: 'flex', justifyContent: 'flex-end', width: '100%' }}>
        <Button onClick={() => void load()} disabled={loading}>
          Refresh
        </Button>
      </Space>

      {actionError !== null ? (
        <Alert type="error" showIcon role="alert" title={actionError} />
      ) : null}

      <Card title="Pending" aria-label="Pending">
        <Text type="secondary">Pending action approvals</Text>
        {pending.length === 0 ? (
          <div style={{ marginTop: 12 }}>
            <Text type="secondary">No pending interception approvals.</Text>
          </div>
        ) : (
          <Space orientation="vertical" size="middle" style={{ width: '100%', marginTop: 12 }}>
            <div>
              <label htmlFor="approval-note">Decision note (optional)</label>
              <Input
                id="approval-note"
                value={decisionReason}
                onChange={(event) => setDecisionReason(event.target.value)}
                maxLength={1000}
              />
            </div>
            <Table<ApprovalSummary>
              rowKey="id"
              aria-label="Pending action approvals"
              size="small"
              pagination={false}
              columns={pendingColumns}
              dataSource={pending}
            />
          </Space>
        )}
      </Card>

      <Card title="History" aria-label="History">
        <Text type="secondary">Approval history</Text>
        {history.length === 0 ? (
          <div style={{ marginTop: 12 }}>
            <Text type="secondary">No decisions recorded.</Text>
          </div>
        ) : (
          <div style={{ marginTop: 12 }}>
            <Table<ApprovalSummary>
              rowKey="id"
              aria-label="Approval history"
              size="small"
              pagination={false}
              columns={historyColumns}
              dataSource={history}
            />
          </div>
        )}
      </Card>
    </Space>
  );
}
