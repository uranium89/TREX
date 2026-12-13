import { useCallback, useEffect, useState } from 'react';

import {
  Alert,
  App,
  Button,
  Card,
  Col,
  Drawer,
  Form,
  Input,
  Row,
  Space,
  Switch,
  Table,
  Typography
} from 'antd';

import { ApiError } from '../../api/client';
import {
  deleteMcpServer,
  listMcpServers,
  probeMcpServer,
  registerMcpServer,
  setMcpEnabled
} from '../../api/system';
import type { McpServer } from '../../api/types';
import ConfirmActionModal from '../../components/common/ConfirmActionModal';
import StatusBadge from '../../components/common/StatusBadge';
import { formatUtc } from '../../lib/format';

const { Title, Text, Paragraph } = Typography;

interface RegisterValues {
  name: string;
  endpoint: string;
  version: number;
  enabled: boolean;
}

function loadErrorText(caught: unknown): string {
  if (caught instanceof ApiError && caught.status === 403) {
    return `403 Forbidden — ${caught.message} (an administrative capability is required.)`;
  }

  return caught instanceof Error ? caught.message : 'MCP servers could not be loaded.';
}

export default function SystemMcpPage() {
  const { message } = App.useApp();
  const [form] = Form.useForm<RegisterValues>();
  const [servers, setServers] = useState<McpServer[]>([]);
  const [loading, setLoading] = useState(true);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [probeTools, setProbeTools] = useState<string[]>([]);
  const [probeServer, setProbeServer] = useState<McpServer | null>(null);
  const [confirmDelete, setConfirmDelete] = useState<McpServer | null>(null);

  const load = useCallback(
    async (signal?: AbortSignal) => {
      setLoading(true);
      setError(null);
      try {
        const result = await listMcpServers(signal);
        if (!signal?.aborted) {
          setServers(result);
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

  async function handleRegister(values: RegisterValues): Promise<void> {
    setBusy(true);
    setError(null);
    try {
      await registerMcpServer(values);
      form.resetFields();
      message.success('MCP server registered.');
      await load();
    } catch (caught) {
      setError(
        caught instanceof Error ? caught.message : 'The server could not be registered.'
      );
    } finally {
      setBusy(false);
    }
  }

  async function handleToggle(server: McpServer): Promise<void> {
    setBusy(true);
    setError(null);
    try {
      await setMcpEnabled(server.id, !server.isEnabled);
      message.success(
        server.isEnabled ? 'MCP server disabled.' : 'MCP server enabled.'
      );
      await load();
    } catch (caught) {
      setError(loadErrorText(caught));
    } finally {
      setBusy(false);
    }
  }

  async function handleProbe(server: McpServer): Promise<void> {
    setBusy(true);
    setError(null);
    try {
      const tools = await probeMcpServer(server.id);
      setProbeServer(server);
      setProbeTools(tools);
    } catch (caught) {
      setError(
        caught instanceof Error ? caught.message : 'The probe failed.'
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
      await deleteMcpServer(confirmDelete.id);
      message.success('MCP server deleted.');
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
            MCP servers
          </Title>
          <Paragraph type="secondary" style={{ marginBottom: 0 }}>
            Governed registry. Endpoints resolving to loopback/private/metadata
            addresses are rejected.
          </Paragraph>
        </div>

        {error !== null ? (
          <Alert type="error" showIcon role="alert" title={error} />
        ) : null}

        <Row gutter={[24, 24]}>
          <Col xs={24} lg={12}>
            <Card title="Registered servers" aria-label="Registered servers">
              {servers.length === 0 ? (
                <Text type="secondary">
                  {loading ? 'Loading…' : 'No MCP servers registered.'}
                </Text>
              ) : (
                <Table<McpServer>
                  rowKey="id"
                  aria-label="Registered MCP servers"
                  size="small"
                  pagination={false}
                  loading={loading}
                  dataSource={servers}
                  columns={[
                    {
                      title: 'Name',
                      key: 'name',
                      render: (_value: unknown, server) => (
                        <span>
                          {server.name}{' '}
                          <Text type="secondary">v{server.version}</Text>
                        </span>
                      )
                    },
                    {
                      title: 'Endpoint',
                      dataIndex: 'endpoint',
                      key: 'endpoint',
                      render: (value: string) => <Text code>{value}</Text>
                    },
                    {
                      title: 'Enabled',
                      key: 'enabled',
                      render: (_value: unknown, server) => (
                        <Space>
                          <Switch
                            checked={server.isEnabled}
                            disabled={busy}
                            aria-label={`Toggle ${server.name}`}
                            onChange={() => void handleToggle(server)}
                          />
                          <StatusBadge
                            status={server.isEnabled ? 'Active' : 'Disabled'}
                            label={server.isEnabled ? 'Yes' : 'No'}
                          />
                        </Space>
                      )
                    },
                    {
                      title: 'Actions',
                      key: 'actions',
                      render: (_value: unknown, server) => (
                        <Space wrap size="small">
                          <Button
                            size="small"
                            disabled={busy}
                            onClick={() => void handleToggle(server)}
                          >
                            {server.isEnabled ? 'Disable' : 'Enable'}
                          </Button>
                          <Button
                            size="small"
                            disabled={busy}
                            onClick={() => void handleProbe(server)}
                          >
                            Test
                          </Button>
                          <Button
                            danger
                            size="small"
                            disabled={busy}
                            onClick={() => setConfirmDelete(server)}
                          >
                            Delete
                          </Button>
                        </Space>
                      )
                    }
                  ]}
                />
              )}
            </Card>
          </Col>

          <Col xs={24} lg={12}>
            <Card title="Register server" aria-label="Register server">
              <Form<RegisterValues>
                form={form}
                layout="vertical"
                onFinish={(values) => void handleRegister(values)}
                initialValues={{ version: 1, enabled: true }}
              >
                <Form.Item
                  label="Name"
                  name="name"
                  rules={[{ required: true, message: 'Enter a server name.' }]}
                >
                  <Input maxLength={200} />
                </Form.Item>
                <Form.Item
                  label="Endpoint"
                  name="endpoint"
                  rules={[{ required: true, message: 'Enter the MCP endpoint.' }]}
                >
                  <Input placeholder="https://mcp.example.com/rpc" />
                </Form.Item>
                <Form.Item label="Version" name="version">
                  <Input type="number" min={1} />
                </Form.Item>
                <Form.Item name="enabled" valuePropName="checked">
                  <Switch aria-label="Enabled" /> Enabled
                </Form.Item>
                <Button type="primary" htmlType="submit" loading={busy}>
                  Register
                </Button>
              </Form>
            </Card>
          </Col>
        </Row>
      </Space>

      <Drawer
        title={
          probeServer ? `Probe results — ${probeServer.name}` : 'Probe results'
        }
        open={probeServer !== null}
        onClose={() => {
          setProbeServer(null);
          setProbeTools([]);
        }}
        size={480}
        destroyOnHidden
      >
        {probeServer ? (
          <Space orientation="vertical" size="middle" style={{ width: '100%' }}>
            <Text type="secondary">
              Approved by {probeServer.approvedBy} ·{' '}
              {formatUtc(probeServer.approvedAtUtc)}
            </Text>
            {probeTools.length === 0 ? (
              <Text type="secondary">No tools reported by this server.</Text>
            ) : (
              <ul style={{ margin: 0, paddingLeft: 18 }}>
                {probeTools.map((tool) => (
                  <li key={tool}>
                    <Text code>{tool}</Text>
                  </li>
                ))}
              </ul>
            )}
          </Space>
        ) : null}
      </Drawer>

      <ConfirmActionModal
        open={confirmDelete !== null}
        title="Delete MCP server"
        description={`Delete MCP server '${confirmDelete?.name ?? ''}'? Tools bound to it will stop working.`}
        confirmLabel="Delete"
        destructive
        busy={busy}
        onConfirm={() => handleDelete()}
        onCancel={() => setConfirmDelete(null)}
      />
    </main>
  );
}
