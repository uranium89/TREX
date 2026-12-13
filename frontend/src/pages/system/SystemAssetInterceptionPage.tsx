import { useCallback, useEffect, useState } from 'react';

import {
  Alert,
  App,
  Button,
  Card,
  Col,
  Form,
  Input,
  Row,
  Select,
  Space,
  Table,
  Typography
} from 'antd';

import { ApiError } from '../../api/client';
import {
  createAssetInterception,
  deleteAssetInterception,
  listAssetInterception
} from '../../api/system';
import type { AssetInterceptionRule } from '../../api/types';
import ConfirmActionModal from '../../components/common/ConfirmActionModal';
import PageSkeleton from '../../components/common/PageSkeleton';
import StatusBadge from '../../components/common/StatusBadge';

const { Title, Text, Paragraph } = Typography;

const PATTERN_KINDS = ['Host', 'Cidr', 'DomainSuffix'];
const GATE_MODES = ['RequireApproval', 'Deny', 'AllowInRoe'];

interface CreateRuleValues {
  pattern: string;
  patternKind: string;
  gateMode: string;
  notes: string;
}

function loadErrorText(caught: unknown): string {
  if (caught instanceof ApiError && caught.status === 403) {
    return `403 Forbidden — ${caught.message} (an administrative capability is required.)`;
  }

  return caught instanceof Error
    ? caught.message
    : 'Asset interception rules could not be loaded.';
}

export default function SystemAssetInterceptionPage() {
  const { message } = App.useApp();
  const [form] = Form.useForm<CreateRuleValues>();
  const [rules, setRules] = useState<AssetInterceptionRule[]>([]);
  const [loading, setLoading] = useState(true);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [confirmDelete, setConfirmDelete] = useState<AssetInterceptionRule | null>(
    null
  );

  const load = useCallback(
    async (signal?: AbortSignal) => {
      setLoading(true);
      setError(null);
      try {
        const result = await listAssetInterception(signal);
        if (!signal?.aborted) {
          setRules(result);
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

  async function handleCreate(values: CreateRuleValues): Promise<void> {
    setBusy(true);
    setError(null);
    try {
      await createAssetInterception(values);
      form.resetFields();
      message.success('Gate rule created.');
      await load();
    } catch (caught) {
      setError(
        caught instanceof Error ? caught.message : 'The gate rule could not be created.'
      );
    } finally {
      setBusy(false);
    }
  }

  async function handleDelete(): Promise<void> {
    if (confirmDelete === null) {
      return;
    }

    setBusy(true);
    setError(null);
    try {
      await deleteAssetInterception(confirmDelete.id);
      message.success('Gate rule deleted.');
      await load();
    } catch (caught) {
      setError(loadErrorText(caught));
    } finally {
      setBusy(false);
    }
  }

  return (
    <main>
      <Space orientation="vertical" size="large" style={{ width: '100%' }}>
        <div>
          <Title level={2} style={{ margin: 0 }}>
            Asset interception
          </Title>
          <Paragraph type="secondary" style={{ marginBottom: 0 }}>
            Tenant-wide target gates. A deny gate blocks matching assets even
            inside an approved RoE; approval gates require a human decision first.
          </Paragraph>
        </div>

        {error !== null ? (
          <Alert type="error" showIcon role="alert" title={error} />
        ) : null}

        <Row gutter={[24, 24]}>
          <Col xs={24} lg={12}>
            <Card title="Gate rules" aria-label="Gate rules">
              {loading ? (
                <PageSkeleton rows={4} label="Loading gate rules…" />
              ) : rules.length === 0 ? (
                <Paragraph type="secondary">No asset gate rules defined.</Paragraph>
              ) : (
                <Table<AssetInterceptionRule>
                  rowKey="id"
                  aria-label="Asset gate rules"
                  size="small"
                  pagination={false}
                  dataSource={rules}
                  columns={[
                    { title: 'Pattern', dataIndex: 'pattern', key: 'pattern' },
                    {
                      title: 'Kind',
                      dataIndex: 'patternKind',
                      key: 'patternKind'
                    },
                    {
                      title: 'Gate',
                      dataIndex: 'gateMode',
                      key: 'gateMode',
                      render: (value: string) => (
                        <StatusBadge status={value} label={value} />
                      )
                    },
                    { title: 'Notes', dataIndex: 'notes', key: 'notes' },
                    {
                      title: 'Delete',
                      key: 'actions',
                      render: (_value: unknown, rule) => (
                        <Button
                          danger
                          size="small"
                          disabled={busy}
                          onClick={() => setConfirmDelete(rule)}
                        >
                          Delete
                        </Button>
                      )
                    }
                  ]}
                />
              )}
            </Card>
          </Col>

          <Col xs={24} lg={12}>
            <Space orientation="vertical" size="large" style={{ width: '100%' }}>
              <Card title="Create gate rule" aria-label="Create gate rule">
                <Form<CreateRuleValues>
                  form={form}
                  layout="vertical"
                  onFinish={(values) => void handleCreate(values)}
                  initialValues={{ patternKind: 'Host', gateMode: 'RequireApproval' }}
                >
                  <Form.Item
                    label="Pattern"
                    name="pattern"
                    rules={[{ required: true, message: 'Enter a pattern.' }]}
                  >
                    <Input placeholder="admin.lab.example" />
                  </Form.Item>
                  <Form.Item label="Pattern kind" name="patternKind">
                    <Select
                      aria-label="Pattern kind"
                      options={PATTERN_KINDS.map((kind) => ({
                        value: kind,
                        label: kind
                      }))}
                    />
                  </Form.Item>
                  <Form.Item label="Gate mode" name="gateMode">
                    <Select
                      aria-label="Gate mode"
                      options={GATE_MODES.map((mode) => ({
                        value: mode,
                        label: mode
                      }))}
                    />
                  </Form.Item>
                  <Form.Item label="Notes" name="notes">
                    <Input />
                  </Form.Item>
                  <Button type="primary" htmlType="submit" loading={busy}>
                    Create rule
                  </Button>
                </Form>
              </Card>

              <Card title="Target-gate posture" aria-label="Target-gate posture">
                <ul style={{ margin: 0, paddingLeft: 18 }}>
                  <li>
                    <Text strong>AllowInRoe</Text> — the asset follows the approved
                    RoE scope.
                  </li>
                  <li>
                    <Text strong>RequireApproval</Text> — the asset is visible but
                    cannot be scanned until an individual approval exists.
                  </li>
                  <li>
                    <Text strong>Deny</Text> — the asset is blocked regardless of
                    RoE.
                  </li>
                  <li>
                    <Text strong>PendingTargetApproval</Text> — outside known
                    scope; never scanned automatically.
                  </li>
                </ul>
              </Card>
            </Space>
          </Col>
        </Row>
      </Space>

      <ConfirmActionModal
        open={confirmDelete !== null}
        title="Delete gate rule"
        description={`Delete gate rule for '${confirmDelete?.pattern ?? ''}'? Matching assets will fall back to RoE scope checks only.`}
        confirmLabel="Delete"
        destructive
        busy={busy}
        onConfirm={() => handleDelete()}
        onCancel={() => setConfirmDelete(null)}
      />
    </main>
  );
}
