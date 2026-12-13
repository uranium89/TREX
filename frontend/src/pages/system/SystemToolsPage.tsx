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
  Switch,
  Table,
  Typography
} from 'antd';

import { ApiError } from '../../api/client';
import {
  deleteCustomTool,
  getSystemTools,
  listMcpServers,
  registerCustomTool,
  setCustomToolEnabled
} from '../../api/system';
import { ACTION_CLASSES } from '../../api/types';
import type {
  ActionClass,
  BuiltInTool,
  CustomTool,
  McpServer,
  SystemToolsView
} from '../../api/types';
import ConfirmActionModal from '../../components/common/ConfirmActionModal';
import PageSkeleton from '../../components/common/PageSkeleton';
import StatusBadge from '../../components/common/StatusBadge';
import { formatUtc } from '../../lib/format';

const { Title, Text, Paragraph } = Typography;

interface RegisterToolValues {
  name: string;
  mcpServerId?: string;
  remoteName: string;
  description: string;
  actionClass: ActionClass;
  parametersSchemaJson: string;
}

function loadErrorText(caught: unknown): string {
  if (caught instanceof ApiError && caught.status === 403) {
    return `403 Forbidden — ${caught.message} (an administrative capability is required.)`;
  }

  return caught instanceof Error ? caught.message : 'Tools could not be loaded.';
}

export default function SystemToolsPage() {
  const { message } = App.useApp();
  const [form] = Form.useForm<RegisterToolValues>();
  const [tools, setTools] = useState<SystemToolsView | null>(null);
  const [servers, setServers] = useState<McpServer[]>([]);
  const [loading, setLoading] = useState(true);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [confirmDelete, setConfirmDelete] = useState<CustomTool | null>(null);

  const load = useCallback(
    async (signal?: AbortSignal) => {
      setLoading(true);
      setError(null);
      try {
        const [loadedTools, loadedServers] = await Promise.all([
          getSystemTools(signal),
          listMcpServers(signal)
        ]);
        if (!signal?.aborted) {
          setTools(loadedTools);
          setServers(loadedServers);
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

  async function handleRegister(values: RegisterToolValues): Promise<void> {
    if (!values.mcpServerId) {
      setError('Select an MCP server.');
      return;
    }

    setBusy(true);
    setError(null);
    try {
      await registerCustomTool({
        name: values.name,
        version: 1,
        description: values.description,
        actionClass: values.actionClass,
        mcpServerId: values.mcpServerId,
        remoteName: values.remoteName,
        targetHostArgument: 'target_host',
        targetPortArgument: 'target_port',
        parametersSchemaJson: values.parametersSchemaJson,
        enabled: true
      });
      form.resetFields();
      message.success('Custom tool registered.');
      await load();
    } catch (caught) {
      setError(
        caught instanceof Error ? caught.message : 'The tool could not be registered.'
      );
    } finally {
      setBusy(false);
    }
  }

  async function handleToggle(tool: CustomTool): Promise<void> {
    setBusy(true);
    setError(null);
    try {
      await setCustomToolEnabled(tool.id, !tool.isEnabled);
      message.success(tool.isEnabled ? 'Tool disabled.' : 'Tool enabled.');
      await load();
    } catch (caught) {
      setError(loadErrorText(caught));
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
      await deleteCustomTool(confirmDelete.id);
      message.success('Custom tool deleted.');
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
            Tools
          </Title>
          <Paragraph type="secondary" style={{ marginBottom: 0 }}>
            Built-in platform tools plus governed custom tools bound to registered
            MCP servers.
          </Paragraph>
        </div>

        {error !== null ? (
          <Alert type="error" showIcon role="alert" title={error} />
        ) : null}

        {loading ? (
          <PageSkeleton rows={5} label="Loading tools…" />
        ) : (
          <Row gutter={[24, 24]}>
            <Col xs={24} lg={12}>
              <Space orientation="vertical" size="large" style={{ width: '100%' }}>
                <Card title="Built-in tools" aria-label="Built-in tools">
                  <Table<BuiltInTool>
                    rowKey="name"
                    size="small"
                    pagination={false}
                    dataSource={tools?.builtIn ?? []}
                    columns={[
                      { title: 'Name', dataIndex: 'name', key: 'name' },
                      {
                        title: 'Reference',
                        dataIndex: 'reference',
                        key: 'reference',
                        render: (value: string) => <Text code>{value}</Text>
                      },
                      { title: 'Purpose', dataIndex: 'purpose', key: 'purpose' }
                    ]}
                  />
                </Card>

                <Card title="Custom tools" aria-label="Custom tools">
                  {(tools?.custom ?? []).length === 0 ? (
                    <Text type="secondary">No custom tools registered.</Text>
                  ) : (
                    <Table<CustomTool>
                      rowKey="id"
                      size="small"
                      pagination={false}
                      dataSource={tools?.custom ?? []}
                      columns={[
                        {
                          title: 'Name',
                          key: 'name',
                          render: (_value: unknown, tool) => (
                            <span>
                              {tool.name}{' '}
                              <Text type="secondary">v{tool.version}</Text>
                            </span>
                          )
                        },
                        {
                          title: 'Class',
                          dataIndex: 'actionClass',
                          key: 'actionClass',
                          render: (value: string) => (
                            <StatusBadge status={value} />
                          )
                        },
                        {
                          title: 'Enabled',
                          key: 'enabled',
                          render: (_value: unknown, tool) => (
                            <Space>
                              <Switch
                                checked={tool.isEnabled}
                                disabled={busy}
                                aria-label={`Toggle ${tool.name}`}
                                onChange={() => void handleToggle(tool)}
                              />
                              <StatusBadge
                                status={tool.isEnabled ? 'Active' : 'Disabled'}
                                label={tool.isEnabled ? 'Yes' : 'No'}
                              />
                            </Space>
                          )
                        },
                        {
                          title: 'Actions',
                          key: 'actions',
                          render: (_value: unknown, tool) => (
                            <Space wrap size="small">
                              <Button
                                size="small"
                                disabled={busy}
                                onClick={() => void handleToggle(tool)}
                              >
                                {tool.isEnabled ? 'Disable' : 'Enable'}
                              </Button>
                              <Button
                                danger
                                size="small"
                                disabled={busy}
                                onClick={() => setConfirmDelete(tool)}
                              >
                                Delete
                              </Button>
                            </Space>
                          )
                        }
                      ]}
                    />
                  )}
                  {tools && tools.custom.length > 0 ? (
                    <Text type="secondary" style={{ display: 'block', marginTop: 8 }}>
                      Registered{' '}
                      {formatUtc(
                        (tools.custom[0] as CustomTool).createdAtUtc
                      )}{' '}
                      by {(tools.custom[0] as CustomTool).approvedBy}
                    </Text>
                  ) : null}
                </Card>
              </Space>
            </Col>

            <Col xs={24} lg={12}>
              <Card title="Register custom tool" aria-label="Register custom tool">
                <Form<RegisterToolValues>
                  form={form}
                  layout="vertical"
                  onFinish={(values) => void handleRegister(values)}
                  initialValues={{
                    actionClass: 'Passive',
                    parametersSchemaJson: '{"type":"object","properties":{}}'
                  }}
                >
                  <Form.Item
                    label="Name"
                    name="name"
                    rules={[{ required: true, message: 'Enter a tool name.' }]}
                  >
                    <Input />
                  </Form.Item>
                  <Form.Item
                    label="MCP server"
                    name="mcpServerId"
                    rules={[{ required: true, message: 'Select an MCP server.' }]}
                  >
                    <Select
                      aria-label="MCP server"
                      placeholder="Select a server"
                      options={servers.map((server) => ({
                        value: server.id,
                        label: server.name
                      }))}
                    />
                  </Form.Item>
                  <Form.Item
                    label="Remote name"
                    name="remoteName"
                    rules={[{ required: true, message: 'Enter the remote tool name.' }]}
                  >
                    <Input />
                  </Form.Item>
                  <Form.Item label="Description" name="description">
                    <Input maxLength={1000} />
                  </Form.Item>
                  <Form.Item label="Action class" name="actionClass">
                    <Select
                      aria-label="Action class"
                      options={ACTION_CLASSES.map((actionClass) => ({
                        value: actionClass,
                        label: actionClass
                      }))}
                    />
                  </Form.Item>
                  <Form.Item
                    label="Parameters schema (JSON)"
                    name="parametersSchemaJson"
                  >
                    <Input.TextArea rows={4} />
                  </Form.Item>
                  <Button type="primary" htmlType="submit" loading={busy}>
                    Register tool
                  </Button>
                </Form>
              </Card>
            </Col>
          </Row>
        )}
      </Space>

      <ConfirmActionModal
        open={confirmDelete !== null}
        title="Delete custom tool"
        description={`Delete custom tool '${confirmDelete?.name ?? ''}'? This cannot be undone.`}
        confirmLabel="Delete"
        destructive
        busy={busy}
        onConfirm={() => handleDelete()}
        onCancel={() => setConfirmDelete(null)}
      />
    </main>
  );
}
