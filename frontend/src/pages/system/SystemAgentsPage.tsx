import { useCallback, useEffect, useState } from 'react';

import {
  Alert,
  App,
  Button,
  Card,
  Col,
  Form,
  Input,
  Modal,
  Row,
  Space,
  Tag,
  Typography
} from 'antd';

import { ApiError } from '../../api/client';
import {
  createAgent,
  deleteAgent,
  listAgents,
  updateAgent
} from '../../api/system';
import type { AgentDefinition } from '../../api/types';
import ConfirmActionModal from '../../components/common/ConfirmActionModal';
import PageSkeleton from '../../components/common/PageSkeleton';

const { Title, Paragraph } = Typography;

interface AgentFormValues {
  key: string;
  displayName: string;
  description: string;
  systemPrompt: string;
  modelProfileId?: string;
}

function loadErrorText(caught: unknown): string {
  if (caught instanceof ApiError && caught.status === 403) {
    return `403 Forbidden — ${caught.message} (an administrative capability is required.)`;
  }

  return caught instanceof Error ? caught.message : 'Agents could not be loaded.';
}

export default function SystemAgentsPage() {
  const { message } = App.useApp();
  const [form] = Form.useForm<AgentFormValues>();
  const [agents, setAgents] = useState<AgentDefinition[]>([]);
  const [editing, setEditing] = useState<AgentDefinition | null>(null);
  const [loading, setLoading] = useState(true);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [editorOpen, setEditorOpen] = useState(false);
  const [editorError, setEditorError] = useState<string | null>(null);
  const [confirmDelete, setConfirmDelete] = useState<AgentDefinition | null>(null);

  const load = useCallback(
    async (signal?: AbortSignal) => {
      setLoading(true);
      setError(null);
      try {
        const result = await listAgents(signal);
        if (!signal?.aborted) {
          setAgents(result);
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

  function openCreate(): void {
    setEditing(null);
    setEditorError(null);
    form.setFieldsValue({
      key: '',
      displayName: '',
      description: '',
      systemPrompt:
        'Follow the approved Rules of Engagement, scope, and action policy.',
      modelProfileId: ''
    });
    setEditorOpen(true);
  }

  function openEdit(agent: AgentDefinition): void {
    setEditing(agent);
    setEditorError(null);
    form.setFieldsValue({
      key: agent.key,
      displayName: agent.displayName,
      description: agent.description,
      systemPrompt: agent.systemPrompt,
      modelProfileId: agent.modelProfileId ?? ''
    });
    setEditorOpen(true);
  }

  async function handleSave(values: AgentFormValues): Promise<void> {
    setBusy(true);
    setEditorError(null);
    try {
      const request = {
        key: values.key,
        displayName: values.displayName,
        description: values.description,
        systemPrompt: values.systemPrompt,
        modelProfileId: values.modelProfileId?.trim()
          ? values.modelProfileId.trim()
          : null
      };
      if (editing === null) {
        await createAgent(request);
        message.success('Agent created.');
      } else {
        await updateAgent(editing.id, request);
        message.success('Agent saved.');
      }

      setEditorOpen(false);
      form.resetFields();
      await load();
    } catch (caught) {
      setEditorError(
        caught instanceof Error ? caught.message : 'The agent could not be saved.'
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
      await deleteAgent(confirmDelete.id);
      message.success('Agent deleted.');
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
          <Title level={2} style={{ margin: 0 }}>
            Agents
          </Title>
          <Space wrap>
            <Button type="primary" onClick={openCreate}>
              + Create agent
            </Button>
            <Button onClick={() => void load()} disabled={loading}>
              Refresh
            </Button>
          </Space>
        </div>

        {error !== null ? (
          <Alert type="error" showIcon role="alert" title={error} />
        ) : null}

        {loading ? (
          <PageSkeleton rows={4} label="Loading agents…" />
        ) : agents.length === 0 ? (
          <Alert type="info" showIcon title="No agents defined." />
        ) : (
          <Row gutter={[16, 16]}>
            {agents.map((agent) => (
              <Col key={agent.id} xs={24} md={12} xl={8}>
                <Card
                  title={agent.displayName}
                  extra={
                    <Tag color={agent.isBuiltIn ? 'default' : 'blue'}>
                      {agent.isBuiltIn ? 'Built-in' : 'Custom'}
                    </Tag>
                  }
                >
                  <Paragraph>{agent.description}</Paragraph>
                  <Paragraph type="secondary" style={{ fontSize: 12 }}>
                    {agent.key} · MCP {agent.boundMcpIds.length} · Skill{' '}
                    {agent.boundSkillIds.length} · Tools{' '}
                    {agent.boundToolIds.length}
                  </Paragraph>
                  <Space wrap>
                    <Button size="small" onClick={() => openEdit(agent)}>
                      Edit
                    </Button>
                    {!agent.isBuiltIn ? (
                      <Button
                        danger
                        size="small"
                        disabled={busy}
                        onClick={() => setConfirmDelete(agent)}
                      >
                        Delete
                      </Button>
                    ) : null}
                  </Space>
                </Card>
              </Col>
            ))}
          </Row>
        )}
      </Space>

      <Modal
        title={editing ? `Edit ${editing.displayName}` : 'Create agent'}
        open={editorOpen}
        onCancel={() => setEditorOpen(false)}
        footer={null}
        destroyOnHidden
        width={640}
      >
        {editorError !== null ? (
          <Alert
            type="error"
            showIcon
            role="alert"
            title={editorError}
            style={{ marginBottom: 16 }}
          />
        ) : null}
        <Form<AgentFormValues>
          form={form}
          layout="vertical"
          onFinish={(values) => void handleSave(values)}
        >
          <Form.Item
            label="Key"
            name="key"
            rules={[{ required: true, message: 'Enter an agent key.' }]}
          >
            <Input
              maxLength={80}
              disabled={editing?.isBuiltIn === true}
            />
          </Form.Item>
          <Form.Item
            label="Display name"
            name="displayName"
            rules={[{ required: true, message: 'Enter a display name.' }]}
          >
            <Input maxLength={200} />
          </Form.Item>
          <Form.Item label="Description" name="description">
            <Input maxLength={1000} />
          </Form.Item>
          <Form.Item label="System prompt" name="systemPrompt">
            <Input.TextArea rows={6} maxLength={8000} />
          </Form.Item>
          <Form.Item
            label="Model profile override (optional)"
            name="modelProfileId"
          >
            <Input maxLength={200} />
          </Form.Item>
          <Space>
            <Button onClick={() => setEditorOpen(false)}>Cancel</Button>
            <Button type="primary" htmlType="submit" loading={busy}>
              Save
            </Button>
          </Space>
        </Form>
      </Modal>

      <ConfirmActionModal
        open={confirmDelete !== null}
        title="Delete agent"
        description={`Delete agent '${confirmDelete?.displayName ?? ''}'? This cannot be undone.`}
        confirmLabel="Delete"
        destructive
        busy={busy}
        onConfirm={() => handleDelete()}
        onCancel={() => setConfirmDelete(null)}
      />
    </main>
  );
}
