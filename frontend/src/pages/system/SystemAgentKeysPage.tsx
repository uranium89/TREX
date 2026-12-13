import { useCallback, useEffect, useState } from 'react';

import {
  Alert,
  App,
  Button,
  Card,
  Checkbox,
  Form,
  Input,
  InputNumber,
  Modal,
  Space,
  Table,
  Typography
} from 'antd';

import { ApiError } from '../../api/client';
import {
  createAgentKey,
  listAgentKeys,
  revokeAgentKey,
  rotateAgentKey
} from '../../api/system';
import { CAPABILITIES } from '../../api/types';
import type { ApiKeyCreated, ApiKeySummary } from '../../api/types';
import ConfirmActionModal from '../../components/common/ConfirmActionModal';
import PageSkeleton from '../../components/common/PageSkeleton';
import StatusBadge from '../../components/common/StatusBadge';
import { formatUtc } from '../../lib/format';

const { Title, Paragraph } = Typography;

interface CreateKeyValues {
  name: string;
  expiresInDays?: number | null;
  capabilities: string[];
}

function loadErrorText(caught: unknown): string {
  if (caught instanceof ApiError && caught.status === 403) {
    return `403 Forbidden — ${caught.message} (an administrative capability is required.)`;
  }

  return caught instanceof Error ? caught.message : 'Agent keys could not be loaded.';
}

export default function SystemAgentKeysPage() {
  const { message } = App.useApp();
  const [form] = Form.useForm<CreateKeyValues>();
  const [keys, setKeys] = useState<ApiKeySummary[]>([]);
  const [createdKey, setCreatedKey] = useState<ApiKeyCreated | null>(null);
  const [loading, setLoading] = useState(true);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [modalError, setModalError] = useState<string | null>(null);
  const [createOpen, setCreateOpen] = useState(false);
  const [confirmKey, setConfirmKey] = useState<ApiKeySummary | null>(null);

  const load = useCallback(
    async (signal?: AbortSignal) => {
      setLoading(true);
      setError(null);
      try {
        const result = await listAgentKeys(signal);
        if (!signal?.aborted) {
          setKeys(result);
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

  async function handleCreate(values: CreateKeyValues): Promise<void> {
    setBusy(true);
    setModalError(null);
    try {
      const expiresAtUtc =
        values.expiresInDays !== null &&
        values.expiresInDays !== undefined &&
        values.expiresInDays > 0
          ? new Date(
              Date.now() + values.expiresInDays * 24 * 3600_000
            ).toISOString()
          : null;
      const created = await createAgentKey({
        name: values.name,
        capabilities: values.capabilities ?? [],
        expiresAtUtc
      });
      form.resetFields();
      setCreateOpen(false);
      setCreatedKey(created);
      message.success('Agent key created.');
      await load();
    } catch (caught) {
      setModalError(
        caught instanceof Error ? caught.message : 'The key could not be created.'
      );
    } finally {
      setBusy(false);
    }
  }

  async function handleRotate(key: ApiKeySummary): Promise<void> {
    setBusy(true);
    setError(null);
    try {
      setCreatedKey(await rotateAgentKey(key.id));
      message.success('Agent key rotated.');
      await load();
    } catch (caught) {
      setError(loadErrorText(caught));
    } finally {
      setBusy(false);
    }
  }

  async function handleRevoke(): Promise<void> {
    if (confirmKey === null) {
      return;
    }

    setBusy(true);
    setError(null);
    try {
      await revokeAgentKey(confirmKey.id);
      message.success('Agent key revoked.');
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
        <div
          style={{
            display: 'flex',
            flexWrap: 'wrap',
            alignItems: 'center',
            justifyContent: 'space-between',
            gap: 12
          }}
        >
          <div>
            <Title level={2} style={{ margin: 0 }}>
              Agent keys
            </Title>
            <Paragraph type="secondary" style={{ marginBottom: 0 }}>
              Machine credentials for MCP/agent access. Keys are shown once; only
              their hash is stored.
            </Paragraph>
          </div>
          <Space wrap>
            <Button
              type="primary"
              onClick={() => {
                setModalError(null);
                form.setFieldsValue({ capabilities: ['ReadEvidence'] });
                setCreateOpen(true);
              }}
            >
              + Create key
            </Button>
            <Button onClick={() => void load()} disabled={loading}>
              Refresh
            </Button>
          </Space>
        </div>

        {error !== null ? (
          <Alert type="error" showIcon role="alert" title={error} />
        ) : null}

        {createdKey !== null ? (
          <Modal
            title={`Key for ${createdKey.name} — copy it now; it will not be shown again.`}
            open={createdKey !== null}
            onCancel={() => setCreatedKey(null)}
            footer={[
              <Button key="dismiss" onClick={() => setCreatedKey(null)}>
                Dismiss
              </Button>
            ]}
            destroyOnHidden
          >
            <pre style={{ whiteSpace: 'pre-wrap', wordBreak: 'break-all', margin: 0 }}>
              {createdKey.plaintextKey}
            </pre>
            <Paragraph type="secondary" style={{ marginTop: 12 }}>
              Closing this dialog permanently discards the plaintext; only its hash
              is stored server-side.
            </Paragraph>
          </Modal>
        ) : null}

        {loading ? (
          <PageSkeleton rows={4} label="Loading agent keys…" />
        ) : keys.length === 0 ? (
          <Alert
            type="info"
            showIcon
            title="No agent keys for this tenant."
          />
        ) : (
          <Card>
            <Table<ApiKeySummary>
              rowKey="id"
              aria-label="Tenant agent keys"
              columns={[
                { title: 'Name', dataIndex: 'name', key: 'name' },
                {
                  title: 'Capabilities',
                  dataIndex: 'capabilities',
                  key: 'capabilities',
                  render: (value: string[]) => value.join(', ')
                },
                {
                  title: 'Status',
                  key: 'status',
                  render: (_value: unknown, key) => (
                    <StatusBadge
                      status={key.revokedAtUtc === null ? 'Active' : 'Disabled'}
                      label={
                        key.revokedAtUtc === null
                          ? 'Active'
                          : `Revoked ${formatUtc(key.revokedAtUtc)}`
                      }
                    />
                  )
                },
                {
                  title: 'Last used',
                  dataIndex: 'lastUsedAtUtc',
                  key: 'lastUsedAtUtc',
                  render: (value: string) => formatUtc(value)
                },
                {
                  title: 'Actions',
                  key: 'actions',
                  render: (_value: unknown, key) => (
                    <Space size="small">
                      <Button
                        size="small"
                        disabled={busy}
                        onClick={() => void handleRotate(key)}
                      >
                        Rotate
                      </Button>
                      <Button
                        danger
                        size="small"
                        disabled={busy || key.revokedAtUtc !== null}
                        onClick={() => setConfirmKey(key)}
                      >
                        Revoke
                      </Button>
                    </Space>
                  )
                }
              ]}
              dataSource={keys}
              pagination={false}
            />
          </Card>
        )}
      </Space>

      <Modal
        title="Create agent key"
        open={createOpen}
        onCancel={() => {
          form.resetFields();
          setCreateOpen(false);
        }}
        footer={null}
        destroyOnHidden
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
        <Form<CreateKeyValues>
          form={form}
          layout="vertical"
          onFinish={(values) => void handleCreate(values)}
        >
          <Form.Item
            label="Name"
            name="name"
            rules={[{ required: true, message: 'Enter a key name.' }]}
          >
            <Input maxLength={200} />
          </Form.Item>
          <Form.Item
            label="Expires in days (blank = never)"
            name="expiresInDays"
          >
            <InputNumber min={1} style={{ width: '100%' }} />
          </Form.Item>
          <Form.Item label="Capabilities" name="capabilities">
            <Checkbox.Group
              options={CAPABILITIES.map((capability) => ({
                label: capability,
                value: capability
              }))}
            />
          </Form.Item>
          <Space>
            <Button
              onClick={() => {
                form.resetFields();
                setCreateOpen(false);
              }}
            >
              Cancel
            </Button>
            <Button type="primary" htmlType="submit" loading={busy}>
              Create
            </Button>
          </Space>
        </Form>
      </Modal>

      <ConfirmActionModal
        open={confirmKey !== null}
        title="Revoke agent key"
        description={`Revoke key '${confirmKey?.name ?? ''}'? Agents using it will lose access immediately.`}
        confirmLabel="Revoke key"
        destructive
        busy={busy}
        onConfirm={() => handleRevoke()}
        onCancel={() => setConfirmKey(null)}
      />
    </main>
  );
}
