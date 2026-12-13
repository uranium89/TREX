import { useCallback, useEffect, useState } from 'react';

import {
  Alert,
  App,
  Button,
  Card,
  Checkbox,
  Col,
  Form,
  Input,
  Row,
  Space,
  Typography
} from 'antd';

import { ApiError } from '../../api/client';
import { createSkill, deleteSkill, listSkills, updateSkill } from '../../api/system';
import type { SkillDefinition } from '../../api/types';
import ConfirmActionModal from '../../components/common/ConfirmActionModal';
import PageSkeleton from '../../components/common/PageSkeleton';
import StatusBadge from '../../components/common/StatusBadge';

const { Title, Text, Paragraph } = Typography;

interface SkillFormValues {
  name: string;
  description: string;
  contentMarkdown: string;
  enabled: boolean;
}

function loadErrorText(caught: unknown): string {
  if (caught instanceof ApiError && caught.status === 403) {
    return `403 Forbidden — ${caught.message} (an administrative capability is required.)`;
  }

  return caught instanceof Error ? caught.message : 'Skills could not be loaded.';
}

export default function SystemSkillsPage() {
  const { message } = App.useApp();
  const [form] = Form.useForm<SkillFormValues>();
  const [skills, setSkills] = useState<SkillDefinition[]>([]);
  const [editingId, setEditingId] = useState<string | null>(null);
  const [loading, setLoading] = useState(true);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [confirmDelete, setConfirmDelete] = useState<SkillDefinition | null>(null);

  const load = useCallback(
    async (signal?: AbortSignal) => {
      setLoading(true);
      setError(null);
      try {
        const result = await listSkills(signal);
        if (!signal?.aborted) {
          setSkills(result);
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

  function editSkill(skill: SkillDefinition): void {
    setEditingId(skill.id);
    form.setFieldsValue({
      name: skill.name,
      description: skill.description,
      contentMarkdown: skill.contentMarkdown,
      enabled: skill.enabled
    });
  }

  function resetForm(): void {
    setEditingId(null);
    form.setFieldsValue({
      name: '',
      description: '',
      contentMarkdown: '',
      enabled: true
    });
  }

  async function handleSave(values: SkillFormValues): Promise<void> {
    setBusy(true);
    setError(null);
    try {
      if (editingId === null) {
        await createSkill(values);
        message.success('Skill created.');
      } else {
        await updateSkill(editingId, values);
        message.success('Skill saved.');
      }

      resetForm();
      await load();
    } catch (caught) {
      setError(
        caught instanceof Error ? caught.message : 'The skill could not be saved.'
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
      await deleteSkill(confirmDelete.id);
      message.success('Skill deleted.');
      if (editingId === confirmDelete.id) {
        resetForm();
      }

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
            Skills
          </Title>
          <Paragraph type="secondary" style={{ marginBottom: 0 }}>
            Reusable playbooks are untrusted guidance. They cannot override RoE,
            scope, or tool allowlists.
          </Paragraph>
        </div>

        {error !== null ? (
          <Alert type="error" showIcon role="alert" title={error} />
        ) : null}

        <Row gutter={[24, 24]}>
          <Col xs={24} lg={12}>
            <Card title="Skill library" aria-label="Skill library">
              {loading ? (
                <PageSkeleton rows={4} label="Loading skills…" />
              ) : skills.length === 0 ? (
                <Text type="secondary">No skills defined.</Text>
              ) : (
                <Space orientation="vertical" size="middle" style={{ width: '100%' }}>
                  {skills.map((skill) => (
                    <Card
                      key={skill.id}
                      title={skill.name}
                      extra={
                        <StatusBadge
                          status={skill.enabled ? 'Active' : 'Disabled'}
                          label={skill.enabled ? 'Enabled' : 'Disabled'}
                        />
                      }
                    >
                      <Paragraph>{skill.description}</Paragraph>
                      <Space wrap>
                        <Button size="small" onClick={() => editSkill(skill)}>
                          Edit
                        </Button>
                        <Button
                          danger
                          size="small"
                          disabled={busy}
                          onClick={() => setConfirmDelete(skill)}
                        >
                          Delete
                        </Button>
                      </Space>
                    </Card>
                  ))}
                </Space>
              )}
            </Card>
          </Col>

          <Col xs={24} lg={12}>
            <Card
              title={editingId === null ? 'Create skill' : 'Edit skill'}
              aria-label="Skill editor"
            >
              <Form<SkillFormValues>
                form={form}
                layout="vertical"
                onFinish={(values) => void handleSave(values)}
                initialValues={{ enabled: true }}
              >
                <Form.Item
                  label="Name"
                  name="name"
                  rules={[{ required: true, message: 'Enter a skill name.' }]}
                >
                  <Input maxLength={200} />
                </Form.Item>
                <Form.Item label="Description" name="description">
                  <Input maxLength={1000} />
                </Form.Item>
                <Form.Item label="Playbook (Markdown)" name="contentMarkdown">
                  <Input.TextArea rows={10} />
                </Form.Item>
                <Form.Item name="enabled" valuePropName="checked">
                  <Checkbox>Enabled</Checkbox>
                </Form.Item>
                <Space>
                  <Button type="primary" htmlType="submit" loading={busy}>
                    Save
                  </Button>
                  <Button type="text" onClick={resetForm}>
                    Clear
                  </Button>
                </Space>
              </Form>
            </Card>
          </Col>
        </Row>
      </Space>

      <ConfirmActionModal
        open={confirmDelete !== null}
        title="Delete skill"
        description={`Delete skill '${confirmDelete?.name ?? ''}'? This cannot be undone.`}
        confirmLabel="Delete"
        destructive
        busy={busy}
        onConfirm={() => handleDelete()}
        onCancel={() => setConfirmDelete(null)}
      />
    </main>
  );
}
