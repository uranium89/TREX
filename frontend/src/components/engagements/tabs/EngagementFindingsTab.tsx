import { useCallback, useEffect, useState } from 'react';

import { Alert, App, Button, Card, Space, Table, Typography } from 'antd';
import { useNavigate } from 'react-router-dom';

import { listFindings } from '../../../api/findings';
import type { FindingListItem } from '../../../api/types';
import CreateFindingModal from '../../findings/CreateFindingModal';
import PageSkeleton from '../../common/PageSkeleton';
import StatusBadge from '../../common/StatusBadge';

const { Text } = Typography;

export default function EngagementFindingsTab({
  engagementId
}: {
  engagementId: string;
}) {
  const { message } = App.useApp();
  const navigate = useNavigate();
  const [findings, setFindings] = useState<FindingListItem[]>([]);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState<string | null>(null);
  const [modalOpen, setModalOpen] = useState(false);

  const load = useCallback(
    async (signal?: AbortSignal) => {
      setLoading(true);
      setError(null);
      try {
        const result = await listFindings(
          { engagementId, page: 1, pageSize: 100 },
          signal
        );
        if (!signal?.aborted) {
          setFindings(result.items);
        }
      } catch (caught) {
        if (!signal?.aborted) {
          setError(
            caught instanceof Error ? caught.message : 'Findings could not be loaded.'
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

  return (
    <Space orientation="vertical" size="large" style={{ width: '100%' }}>
      <Space wrap style={{ display: 'flex', justifyContent: 'flex-end', width: '100%' }}>
        <Button onClick={() => navigate('/findings')}>
          Open cross-engagement workspace
        </Button>
        <Button onClick={() => void load()} disabled={loading}>
          Refresh
        </Button>
        <Button type="primary" onClick={() => setModalOpen(true)}>
          Create finding
        </Button>
      </Space>

      {loading ? (
        <PageSkeleton rows={4} label="Loading findings…" />
      ) : error !== null ? (
        <Alert type="error" showIcon role="alert" title={error} />
      ) : findings.length === 0 ? (
        <Alert
          type="info"
          showIcon
          title="No findings recorded for this engagement."
        />
      ) : (
        <Card
          title="Engagement findings"
          aria-label="Engagement findings"
        >
          <Text type="secondary">
            {findings.length} finding(s) recorded
          </Text>
          <Table<FindingListItem>
            rowKey="id"
            aria-label="Engagement findings"
            size="small"
            pagination={false}
            dataSource={findings}
            columns={[
              {
                title: 'Severity',
                dataIndex: 'severity',
                key: 'severity',
                render: (value: string) => <StatusBadge status={value} />
              },
              { title: 'Title', dataIndex: 'title', key: 'title' },
              {
                title: 'Status',
                dataIndex: 'status',
                key: 'status',
                render: (value: string) => <StatusBadge status={value} />
              },
              {
                title: 'Target',
                key: 'target',
                render: (_value: unknown, finding) =>
                  `${finding.affectedHost}:${finding.affectedPort}`
              },
              {
                title: 'Evidence',
                dataIndex: 'evidenceCount',
                key: 'evidenceCount'
              },
              {
                title: 'Retests',
                key: 'retests',
                render: (_value: unknown, finding) =>
                  `${finding.retestCount} (${finding.latestRetest ?? '—'})`
              }
            ]}
          />
        </Card>
      )}

      <CreateFindingModal
        open={modalOpen}
        lockedEngagementId={engagementId}
        onClose={() => setModalOpen(false)}
        onCreated={async () => {
          message.success('Finding created.');
          await load();
        }}
      />
    </Space>
  );
}
