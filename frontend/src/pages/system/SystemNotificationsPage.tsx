import { useCallback, useEffect, useMemo, useState } from 'react';

import {
  Alert,
  App,
  Button,
  Card,
  Col,
  Row,
  Space,
  Statistic,
  Table,
  Typography
} from 'antd';

import { ApiError } from '../../api/client';
import {
  listNotificationChannels,
  testNotificationChannel
} from '../../api/system';
import type { NotificationChannel } from '../../api/types';
import PageSkeleton from '../../components/common/PageSkeleton';
import StatusBadge from '../../components/common/StatusBadge';

const { Title, Text } = Typography;

function loadErrorText(caught: unknown): string {
  if (caught instanceof ApiError && caught.status === 403) {
    return `403 Forbidden — ${caught.message} (an administrative capability is required.)`;
  }

  return caught instanceof Error
    ? caught.message
    : 'Notification channels could not be loaded.';
}

export default function SystemNotificationsPage() {
  const { message } = App.useApp();
  const [channels, setChannels] = useState<NotificationChannel[]>([]);
  const [loading, setLoading] = useState(true);
  const [busyId, setBusyId] = useState<string | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [statusMessage, setStatusMessage] = useState<string | null>(null);

  const load = useCallback(
    async (signal?: AbortSignal) => {
      setLoading(true);
      setError(null);
      try {
        const result = await listNotificationChannels(signal);
        if (!signal?.aborted) {
          setChannels(result);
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
    []
  );

  useEffect(() => {
    const controller = new AbortController();
    void load(controller.signal);
    return () => controller.abort();
  }, [load]);

  const activeCount = useMemo(
    () => channels.filter((channel) => channel.enabled).length,
    [channels]
  );

  async function handleValidate(channel: NotificationChannel): Promise<void> {
    setBusyId(channel.id);
    setError(null);
    try {
      const result = await testNotificationChannel(channel.kind, channel.id);
      const text = `${channel.kind}: ${result.status} — ${result.detail}`;
      setStatusMessage(text);
      message.info(text);
    } catch (caught) {
      setError(loadErrorText(caught));
    } finally {
      setBusyId(null);
    }
  }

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
            Notifications
          </Title>
          <Button onClick={() => void load()} disabled={loading}>
            Refresh
          </Button>
        </div>

        {statusMessage !== null ? (
          <p role="status" aria-live="polite" className="sr-only">
            {statusMessage}
          </p>
        ) : null}
        {error !== null ? (
          <Alert type="error" showIcon role="alert" title={error} />
        ) : null}

        <Row gutter={[16, 16]}>
          <Col xs={24} sm={8}>
            <Card>
              <Statistic title="Total channels" value={channels.length} />
            </Card>
          </Col>
          <Col xs={24} sm={8}>
            <Card>
              <Statistic title="Active" value={activeCount} />
            </Card>
          </Col>
          <Col xs={24} sm={8}>
            <Card>
              <Statistic
                title="Recent failures"
                value={statusMessage !== null && /fail|error/i.test(statusMessage) ? 1 : 0}
              />
            </Card>
          </Col>
        </Row>

        {loading ? (
          <PageSkeleton rows={4} label="Loading notification channels…" />
        ) : (
          <Card title="Channels" aria-label="Channels">
            {channels.length === 0 ? (
              <Text type="secondary">No notification channels configured.</Text>
            ) : (
              <Table<NotificationChannel>
                rowKey="id"
                size="small"
                pagination={false}
                dataSource={channels}
                columns={[
                  {
                    title: 'Kind',
                    dataIndex: 'kind',
                    key: 'kind',
                    render: (value: string) => <StatusBadge status={value} label={value} />
                  },
                  { title: 'Name', dataIndex: 'name', key: 'name' },
                  {
                    title: 'Target',
                    dataIndex: 'target',
                    key: 'target',
                    render: (value: string) => <Text code>{value}</Text>
                  },
                  {
                    title: 'Enabled',
                    dataIndex: 'enabled',
                    key: 'enabled',
                    render: (value: boolean) => (
                      <StatusBadge
                        status={value ? 'Active' : 'Disabled'}
                        label={value ? 'Yes' : 'No'}
                      />
                    )
                  },
                  {
                    title: 'Secret ref',
                    dataIndex: 'secretReference',
                    key: 'secretReference',
                    render: (value: string | null) => value ?? '—'
                  },
                  {
                    title: 'Validate',
                    key: 'validate',
                    render: (_value: unknown, channel) => (
                      <Button
                        size="small"
                        loading={busyId === channel.id}
                        onClick={() => void handleValidate(channel)}
                      >
                        Validate
                      </Button>
                    )
                  }
                ]}
              />
            )}
          </Card>
        )}

        <Card title="Delivery history" aria-label="Delivery history">
          <Text type="secondary">
            Delivery persistence is not enabled in this deployment; no delivery rows
            are claimed.
          </Text>
        </Card>
      </Space>
    </main>
  );
}
