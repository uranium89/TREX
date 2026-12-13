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
import { useNavigate } from 'react-router-dom';

import { createFinding, listFindings } from '../../../api/governance';
import type {
  CreateFindingRequest,
  FindingListItem,
  FindingSourceKind
} from '../../../api/types';
import PageSkeleton from '../../common/PageSkeleton';
import StatusBadge from '../../common/StatusBadge';

const { Text } = Typography;

const SOURCE_KINDS: FindingSourceKind[] = [
  'AgentProposal',
  'ToolObservation',
  'Human'
];

interface CreateFindingValues {
  title: string;
  summary: string;
  cvssV4Vector: string;
  cvssScore: number;
  cweId?: string;
  affectedHost: string;
  affectedPort: number;
  sourceKind: FindingSourceKind;
  sourceReference: string;
}

export default function EngagementFindingsTab({
  engagementId
}: {
  engagementId: string;
}) {
  const { message } = App.useApp();
  const navigate = useNavigate();
  const [form] = Form.useForm<CreateFindingValues>();
  const [findings, setFindings] = useState<FindingListItem[]>([]);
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

  async function handleCreate(values: CreateFindingValues): Promise<void> {
    setBusy(true);
    setModalError(null);
    try {
      const request: CreateFindingRequest = {
        title: values.title,
        summary: values.summary,
        cvssV4Vector: values.cvssV4Vector,
        cvssScore: values.cvssScore,
        cweId: values.cweId?.trim() ? values.cweId.trim() : null,
        affectedHost: values.affectedHost,
        affectedPort: values.affectedPort,
        sourceKind: values.sourceKind,
        sourceReference: values.sourceReference
      };
      await createFinding(engagementId, request);
      setModalOpen(false);
      form.resetFields();
      message.success('Finding created.');
      await load();
    } catch (caught) {
      setModalError(
        caught instanceof Error ? caught.message : 'The finding could not be created.'
      );
    } finally {
      setBusy(false);
    }
  }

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

      <Modal
        title="Create finding"
        open={modalOpen}
        onCancel={() => setModalOpen(false)}
        footer={null}
        destroyOnHidden
        width={640}
      >
        {modalError !== null ? (
          <Alert
            type="error"
            showIcon
            role="alert"
            title={modalError}
            style={{ marginBottom: 16 }}
          />
        ) : null}
        <Form<CreateFindingValues>
          form={form}
          layout="vertical"
          onFinish={(values) => void handleCreate(values)}
          initialValues={{ sourceKind: 'Human', affectedPort: 443, cvssScore: 0 }}
        >
          <Form.Item
            label="Title"
            name="title"
            rules={[{ required: true, message: 'Enter a title.' }]}
          >
            <Input maxLength={500} />
          </Form.Item>
          <Form.Item
            label="Summary"
            name="summary"
            rules={[{ required: true, message: 'Enter a summary.' }]}
          >
            <Input.TextArea rows={3} maxLength={4000} />
          </Form.Item>
          <Form.Item
            label="CVSS v4 vector"
            name="cvssV4Vector"
            rules={[{ required: true, message: 'Enter the CVSS v4 vector.' }]}
          >
            <Input placeholder="CVSS:4.0/AV:N/AC:L/AT:N/PR:N/UI:N/VC:H/VI:H/VA:H/SC:N/SI:N/SA:N" />
          </Form.Item>
          <Form.Item label="CVSS score" name="cvssScore">
            <Input type="number" min={0} max={10} step={0.1} />
          </Form.Item>
          <Form.Item label="CWE ID (optional)" name="cweId">
            <Input placeholder="CWE-79" />
          </Form.Item>
          <Form.Item
            label="Affected host"
            name="affectedHost"
            rules={[{ required: true, message: 'Enter the affected host.' }]}
          >
            <Input />
          </Form.Item>
          <Form.Item label="Affected port" name="affectedPort">
            <Input type="number" min={1} max={65535} />
          </Form.Item>
          <Form.Item label="Source kind" name="sourceKind">
            <Select
              options={SOURCE_KINDS.map((kind) => ({ value: kind, label: kind }))}
            />
          </Form.Item>
          <Form.Item
            label="Source reference"
            name="sourceReference"
            rules={[{ required: true, message: 'Enter a source reference.' }]}
          >
            <Input />
          </Form.Item>
          <Space>
            <Button onClick={() => setModalOpen(false)}>Cancel</Button>
            <Button type="primary" htmlType="submit" loading={busy}>
              Create finding
            </Button>
          </Space>
        </Form>
      </Modal>
    </Space>
  );
}
