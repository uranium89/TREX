import { useCallback, useEffect, useState } from 'react';

import { Alert, Card, Space, Table, Typography } from 'antd';

import { getTestAssets } from '../../../api/governance';
import type { TestAsset } from '../../../api/types';
import PageSkeleton from '../../common/PageSkeleton';
import StatusBadge from '../../common/StatusBadge';
import { formatUtc } from '../../../lib/format';

const { Text } = Typography;

export default function TestAssetsTab({
  engagementId
}: {
  engagementId: string;
}) {
  const [assets, setAssets] = useState<TestAsset[]>([]);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState<string | null>(null);

  const load = useCallback(
    async (signal?: AbortSignal) => {
      setLoading(true);
      setError(null);
      try {
        const result = await getTestAssets(engagementId, signal);
        if (!signal?.aborted) {
          setAssets(result);
        }
      } catch (caught) {
        if (!signal?.aborted) {
          setError(
            caught instanceof Error ? caught.message : 'Test assets could not be loaded.'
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

  if (loading) {
    return <PageSkeleton rows={4} label="Loading test assets…" />;
  }

  if (error !== null) {
    return <Alert type="error" showIcon role="alert" title={error} />;
  }

  if (assets.length === 0) {
    return (
      <Alert
        type="info"
        showIcon
        title="No assets discovered for this engagement yet."
      />
    );
  }

  return (
    <Space orientation="vertical" size="large" style={{ width: '100%' }}>
      <Alert
        type="info"
        showIcon
        role="status"
        title="Assets outside approved scope remain PendingTargetApproval and are never scanned until authorized."
      />
      <Card title="Engagement test assets">
        <Table<TestAsset>
          rowKey="id"
          aria-label="Engagement test assets"
          size="small"
          pagination={false}
          dataSource={assets}
          columns={[
            { title: 'Asset', dataIndex: 'label', key: 'label' },
            { title: 'Type', dataIndex: 'assetType', key: 'assetType' },
            {
              title: 'Target gate',
              dataIndex: 'targetGateStatus',
              key: 'targetGateStatus',
              render: (value: string) => <StatusBadge status={value} />
            },
            {
              title: 'Coverage',
              dataIndex: 'coverage',
              key: 'coverage',
              render: (value: string) => <StatusBadge status={value} />
            },
            {
              title: 'Discovered (UTC)',
              dataIndex: 'discoveredAtUtc',
              key: 'discoveredAtUtc',
              render: (value: string) => (
                <Text>{formatUtc(value)}</Text>
              )
            }
          ]}
        />
      </Card>
    </Space>
  );
}
