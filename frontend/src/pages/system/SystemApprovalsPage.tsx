import { useCallback, useEffect, useState } from 'react';

import {
  Alert,
  App,
  Button,
  Card,
  Input,
  Select,
  Space,
  Table,
  Tag,
  Typography
} from 'antd';
import type { ColumnsType } from 'antd/es/table';

import { ApiError } from '../../api/client';
import { listApprovalRecords } from '../../api/system';
import { approveApproval, denyApproval } from '../../api/governance';
import type { ApprovalSummary } from '../../api/types';
import { useAuth } from '../../auth/AuthContext';
import PageSkeleton from '../../components/common/PageSkeleton';
import StatusBadge from '../../components/common/StatusBadge';
import { formatUtc } from '../../lib/format';

const { Title, Text } = Typography;

const ALL_VALUE = '__all__';
const STATUSES = ['Pending', 'Approved', 'Denied', 'Consumed', 'Expired'];

function loadErrorText(caught: unknown): string {
  if (caught instanceof ApiError && caught.status === 403) {
    return `403 Forbidden — ${caught.message} (an administrative capability is required.)`;
  }

  return caught instanceof Error ? caught.message : 'Approvals could not be loaded.';
}

export default function SystemApprovalsPage() {
  const { session } = useAuth();
  const { message } = App.useApp();
  const [records, setRecords] = useState<ApprovalSummary[]>([]);
  const [statusFilter, setStatusFilter] = useState(ALL_VALUE);
  const [decidedBy, setDecidedBy] = useState('');
  const [appliedDecidedBy, setAppliedDecidedBy] = useState('');
  const [page, setPage] = useState(1);
  const [pageSize, setPageSize] = useState(20);
  const [total, setTotal] = useState(0);
  const [pendingCount, setPendingCount] = useState(0);
  const [loading, setLoading] = useState(true);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);

  const load = useCallback(
    async (signal?: AbortSignal) => {
      setLoading(true);
      setError(null);
      try {
        const result = await listApprovalRecords(
          {
            status: statusFilter === ALL_VALUE ? undefined : statusFilter,
            decidedBy: appliedDecidedBy || undefined,
            page,
            pageSize
          },
          signal
        );
        if (!signal?.aborted) {
          setRecords(result.items);
          setTotal(result.total);
          if (statusFilter === ALL_VALUE && appliedDecidedBy.length === 0) {
            setPendingCount(
              result.items.filter((item) => item.status === 'Pending').length
            );
          }
        }
      } catch (caught) {
        if (!signal?.aborted) {
          setError(loadErrorText(caught));
        }
      } finally {
        if (!signal?.aborted) {
          setLoading(false);
        }
      }
    },
    [appliedDecidedBy, page, pageSize, statusFilter]
  );

  useEffect(() => {
    const controller = new AbortController();
    void load(controller.signal);
    return () => controller.abort();
  }, [load]);

  async function decide(id: string, approve: boolean): Promise<void> {
    setBusy(true);
    setError(null);
    try {
      if (approve) {
        await approveApproval(id);
        message.success('Approval recorded.');
      } else {
        await denyApproval(id);
        message.success('Approval denied.');
      }

      await load();
    } catch (caught) {
      setError(
        caught instanceof Error ? caught.message : 'The decision could not be recorded.'
      );
    } finally {
      setBusy(false);
    }
  }

  const columns: ColumnsType<ApprovalSummary> = [
    {
      title: 'Requested by',
      dataIndex: 'requestedBy',
      key: 'requestedBy'
    },
    {
      title: 'Action',
      key: 'action',
      render: (_value: unknown, approval) =>
        `${approval.actionClass} / ${approval.actionName}`
    },
    {
      title: 'Target',
      key: 'target',
      render: (_value: unknown, approval) =>
        `${approval.targetHost}:${approval.targetPort}`
    },
    {
      title: 'Reason',
      dataIndex: 'requestReason',
      key: 'requestReason'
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
      title: 'Requested (UTC)',
      dataIndex: 'requestedAtUtc',
      key: 'requestedAtUtc',
      render: (value: string) => formatUtc(value)
    },
    {
      title: 'Decision',
      key: 'decision',
      render: (_value: unknown, approval) => {
        if (approval.status !== 'Pending') {
          return (
            <Text type="secondary">{approval.decisionReason ?? '—'}</Text>
          );
        }

        if (session !== null && approval.requestedBy === session.subject) {
          return <Tag>Self-approval blocked</Tag>;
        }

        return (
          <Space wrap size="small">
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

  return (
    <main>
      <Space orientation="vertical" size="large" style={{ width: '100%' }}>
        <div
          style={{
            display: 'flex',
            flexWrap: 'wrap',
            alignItems: 'center',
            justifyContent: 'space-between',
            gap: 12
          }}
        >
          <Title level={2} style={{ margin: 0 }}>
            Approval records
          </Title>
          <Space wrap>
            <Tag>{pendingCount} pending on this page</Tag>
            <Button onClick={() => void load()} disabled={loading}>
              Refresh
            </Button>
          </Space>
        </div>

        {error !== null ? (
          <Alert type="error" showIcon role="alert" title={error} />
        ) : null}

        <Card title="Approval filters" aria-label="Approval filters">
          <Space wrap>
            <div>
              <label htmlFor="approval-status">Status</label>
              <Select
                id="approval-status"
                aria-label="Approval status"
                value={statusFilter}
                onChange={(value) => {
                  setStatusFilter(value);
                  setPage(1);
                }}
                options={[
                  { value: ALL_VALUE, label: 'All statuses' },
                  ...STATUSES.map((status) => ({ value: status, label: status }))
                ]}
                style={{ width: 180, display: 'block' }}
              />
            </div>
            <div>
              <label htmlFor="approval-decider">Decided by</label>
              <Input
                id="approval-decider"
                value={decidedBy}
                onChange={(event) => setDecidedBy(event.target.value)}
                onPressEnter={() => {
                  setAppliedDecidedBy(decidedBy);
                  setPage(1);
                }}
                style={{ width: 220, display: 'block' }}
              />
            </div>
            <Button
              onClick={() => {
                setAppliedDecidedBy(decidedBy);
                setPage(1);
              }}
            >
              Apply
            </Button>
          </Space>
        </Card>

        {loading && records.length === 0 ? (
          <PageSkeleton rows={5} label="Loading approval records…" />
        ) : (
          <Card>
            <Table<ApprovalSummary>
              rowKey="id"
              aria-label="Approval records"
              columns={columns}
              dataSource={records}
              loading={loading}
              pagination={{
                current: page,
                pageSize,
                total,
                showSizeChanger: true,
                pageSizeOptions: [20, 50, 100],
                onChange: (nextPage, nextPageSize) => {
                  setPage(nextPage);
                  setPageSize(nextPageSize);
                }
              }}
            />
          </Card>
        )}
      </Space>
    </main>
  );
}
