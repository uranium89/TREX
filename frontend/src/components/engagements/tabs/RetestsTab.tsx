import { useCallback, useEffect, useState } from 'react';

import {
  Alert,
  App,
  Button,
  Card,
  Form,
  Input,
  Modal,
  Select,
  Space,
  Table,
  Typography
} from 'antd';

import { createFindingRetest, getEngagementRetests } from '../../../api/governance';
import type {
  EngagementRetestItem,
  FindingRetestResult
} from '../../../api/types';
import PageSkeleton from '../../common/PageSkeleton';
import StatusBadge from '../../common/StatusBadge';
import { formatUtc } from '../../../lib/format';

const { Text } = Typography;

const RESULTS: FindingRetestResult[] = [
  'CannotConfirm',
  'StillReproducible',
  'Fixed'
];

interface RetestFormValues {
  findingId: string;
  method: string;
  result: FindingRetestResult;
  notes?: string;
}

const GUID_PATTERN =
  /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i;

export default function RetestsTab({ engagementId }: { engagementId: string }) {
  const { message } = App.useApp();
  const [form] = Form.useForm<RetestFormValues>();
  const [retests, setRetests] = useState<EngagementRetestItem[]>([]);
  const [loading, setLoading] = useState(true);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [modalOpen, setModalOpen] = useState(false);
  const [modalError, setModalError] = useState<string | null>(null);

  const load = useCallback(
    async (signal?: AbortSignal) => {
      setLoading(true);
      setError(null);
      try {
        const result = await getEngagementRetests(engagementId, signal);
        if (!signal?.aborted) {
          setRetests(result);
        }
      } catch (caught) {
        if (!signal?.aborted) {
          setError(
            caught instanceof Error ? caught.message : 'Retests could not be loaded.'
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

  async function handleSubmit(values: RetestFormValues): Promise<void> {
    setBusy(true);
    setModalError(null);
    if (!GUID_PATTERN.test(values.findingId.trim())) {
      setModalError('Enter a valid finding ID.');
      setBusy(false);
      return;
    }

    try {
      await createFindingRetest(values.findingId.trim(), {
        result: values.result,
        method: values.method,
        toolVersion: 1,
        actionClass: 'ActiveRead',
        notes: values.notes?.trim() ? values.notes.trim() : null
      });
      setModalOpen(false);
      form.resetFields();
      message.success('Retest recorded.');
      await load();
    } catch (caught) {
      setModalError(
        caught instanceof Error ? caught.message : 'The retest could not be recorded.'
      );
    } finally {
      setBusy(false);
    }
  }

  return (
    <Space orientation="vertical" size="large" style={{ width: '100%' }}>
      <Space wrap style={{ display: 'flex', justifyContent: 'space-between', width: '100%' }}>
        <Button onClick={() => void load()} disabled={loading}>
          Refresh
        </Button>
        <Button
          type="primary"
          onClick={() => {
            setModalError(null);
            setModalOpen(true);
          }}
        >
          Run retest
        </Button>
      </Space>

      {loading ? (
        <PageSkeleton rows={4} label="Loading retests…" />
      ) : error !== null ? (
        <Alert type="error" showIcon role="alert" title={error} />
      ) : retests.length === 0 ? (
        <Alert type="info" showIcon title="No retests recorded." />
      ) : (
        <Card title="Engagement retest history">
          <Table<EngagementRetestItem>
            rowKey="retestId"
            aria-label="Engagement retest history"
            size="small"
            pagination={false}
            dataSource={retests}
            columns={[
              {
                title: 'Finding',
                dataIndex: 'findingTitle',
                key: 'findingTitle'
              },
              {
                title: 'Method',
                key: 'method',
                render: (_value: unknown, retest) =>
                  `${retest.method} v${retest.toolVersion}`
              },
              {
                title: 'Result',
                dataIndex: 'result',
                key: 'result',
                render: (value: string) => <StatusBadge status={value} />
              },
              {
                title: 'Triggered by',
                dataIndex: 'actorId',
                key: 'actorId'
              },
              {
                title: 'Time (UTC)',
                dataIndex: 'retestedAtUtc',
                key: 'retestedAtUtc',
                render: (value: string) => formatUtc(value)
              },
              {
                title: 'Notes',
                dataIndex: 'notes',
                key: 'notes',
                render: (value: string | null) => value ?? '—'
              }
            ]}
          />
        </Card>
      )}

      <Modal
        title="Run retest"
        open={modalOpen}
        onCancel={() => setModalOpen(false)}
        footer={null}
        destroyOnHidden
      >
        <Text type="secondary">
          Only verified findings can be retested. The retest is checked against the
          current approved RoE and action policy.
        </Text>
        {modalError !== null ? (
          <Alert
            type="error"
            showIcon
            role="alert"
            title={modalError}
            style={{ margin: '16px 0' }}
          />
        ) : null}
        <Form<RetestFormValues>
          form={form}
          layout="vertical"
          onFinish={(values) => void handleSubmit(values)}
          initialValues={{ method: 'manual', result: 'CannotConfirm' }}
          style={{ marginTop: 16 }}
        >
          <Form.Item
            label="Finding ID"
            name="findingId"
            rules={[{ required: true, message: 'Enter a finding ID.' }]}
          >
            <Input placeholder="00000000-0000-0000-0000-000000000000" />
          </Form.Item>
          <Form.Item label="Method" name="method">
            <Input maxLength={200} />
          </Form.Item>
          <Form.Item label="Result" name="result">
            <Select
              aria-label="Result"
              options={RESULTS.map((result) => ({ value: result, label: result }))}
            />
          </Form.Item>
          <Form.Item label="Notes" name="notes">
            <Input.TextArea rows={3} maxLength={2000} />
          </Form.Item>
          <Space>
            <Button onClick={() => setModalOpen(false)}>Cancel</Button>
            <Button type="primary" htmlType="submit" loading={busy}>
              Run retest
            </Button>
          </Space>
        </Form>
      </Modal>
    </Space>
  );
}
