import { useCallback, useEffect, useState } from 'react';

import {
  Alert,
  App,
  Button,
  Card,
  Col,
  Form,
  Input,
  InputNumber,
  Row,
  Select,
  Space,
  Switch,
  Table,
  Typography
} from 'antd';
import type { ColumnsType } from 'antd/es/table';

import { ApiError } from '../../api/client';
import {
  createInterceptionRule,
  deleteInterceptionRule,
  listInterceptionRules,
  testInterceptionRule,
  updateInterceptionRule
} from '../../api/system';
import type {
  InterceptionRule,
  InterceptionRuleTestResult
} from '../../api/types';
import ConfirmActionModal from '../../components/common/ConfirmActionModal';
import PageSkeleton from '../../components/common/PageSkeleton';
import StatusBadge from '../../components/common/StatusBadge';

const { Title, Paragraph } = Typography;

const MATCHERS = ['String', 'Regex', 'ArgvPrefix'];
const ACTIONS = ['Ask', 'Allow', 'Deny'];

interface RuleFormValues {
  name: string;
  matcherKind: string;
  pattern: string;
  action: string;
  reason: string;
  priority: number;
  enabled: boolean;
}

interface TestFormValues {
  matcherKind: string;
  pattern: string;
  command: string;
}

function loadErrorText(caught: unknown): string {
  if (caught instanceof ApiError && caught.status === 403) {
    return `403 Forbidden — ${caught.message} (an administrative capability is required.)`;
  }

  return caught instanceof Error ? caught.message : 'Rules could not be loaded.';
}

export default function SystemInterceptionRulesPage() {
  const { message } = App.useApp();
  const [ruleForm] = Form.useForm<RuleFormValues>();
  const [testForm] = Form.useForm<TestFormValues>();
  const [rules, setRules] = useState<InterceptionRule[]>([]);
  const [editing, setEditing] = useState<InterceptionRule | null>(null);
  const [testResult, setTestResult] = useState<InterceptionRuleTestResult | null>(
    null
  );
  const [loading, setLoading] = useState(true);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [confirmDelete, setConfirmDelete] = useState<InterceptionRule | null>(null);

  const load = useCallback(
    async (signal?: AbortSignal) => {
      setLoading(true);
      setError(null);
      try {
        const result = await listInterceptionRules(signal);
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

  function resetRuleForm(): void {
    setEditing(null);
    ruleForm.setFieldsValue({
      name: '',
      matcherKind: 'ArgvPrefix',
      pattern: '',
      action: 'Ask',
      reason: '',
      priority: 100,
      enabled: true
    });
  }

  async function handleSaveRule(values: RuleFormValues): Promise<void> {
    setBusy(true);
    setError(null);
    try {
      const request = {
        engagementId: null,
        name: values.name,
        matcherKind: values.matcherKind,
        pattern: values.pattern,
        action: values.action,
        reason: values.reason,
        priority: values.priority,
        enabled: values.enabled
      };
      if (editing === null) {
        await createInterceptionRule(request);
        message.success('Rule created.');
      } else {
        await updateInterceptionRule(editing.id, request);
        message.success('Rule saved.');
      }

      resetRuleForm();
      await load();
    } catch (caught) {
      setError(
        caught instanceof Error ? caught.message : 'The rule could not be saved.'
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
      await deleteInterceptionRule(confirmDelete.id);
      message.success('Rule deleted.');
      await load();
    } catch (caught) {
      setError(loadErrorText(caught));
    } finally {
      setBusy(false);
    }
  }

  async function handleTest(values: TestFormValues): Promise<void> {
    setBusy(true);
    setError(null);
    try {
      setTestResult(await testInterceptionRule(values));
    } catch (caught) {
      setError(
        caught instanceof Error ? caught.message : 'The rule test failed.'
      );
    } finally {
      setBusy(false);
    }
  }

  function startEdit(rule: InterceptionRule): void {
    setEditing(rule);
    ruleForm.setFieldsValue({
      name: rule.name,
      matcherKind: rule.matcherKind,
      pattern: rule.pattern,
      action: rule.action,
      reason: rule.reason,
      priority: rule.priority,
      enabled: rule.enabled
    });
  }

  const columns: ColumnsType<InterceptionRule> = [
    { title: 'Priority', dataIndex: 'priority', key: 'priority' },
    { title: 'Name', dataIndex: 'name', key: 'name' },
    { title: 'Matcher', dataIndex: 'matcherKind', key: 'matcherKind' },
    {
      title: 'Action',
      dataIndex: 'action',
      key: 'action',
      render: (value: string) => <StatusBadge status={value} label={value} />
    },
    {
      title: 'Enabled',
      dataIndex: 'enabled',
      key: 'enabled',
      render: (value: boolean) => (
        <StatusBadge status={value ? 'Active' : 'Disabled'} label={value ? 'Yes' : 'No'} />
      )
    },
    {
      title: 'Delete',
      key: 'actions',
      render: (_value: unknown, rule) => (
        <Space wrap size="small">
          <Button size="small" onClick={() => startEdit(rule)}>
            Edit
          </Button>
          <Button danger size="small" disabled={busy} onClick={() => setConfirmDelete(rule)}>
            Delete
          </Button>
        </Space>
      )
    }
  ];

  return (
    <main>
      <Space orientation="vertical" size="large" style={{ width: '100%' }}>
        <div>
          <Title level={2} style={{ margin: 0 }}>
            Interception rules
          </Title>
          <Paragraph type="secondary" style={{ marginBottom: 0 }}>
            Command interception rules are checked before execution; a match can
            ask, allow, or deny. Destructive actions stay approval-bound.
          </Paragraph>
        </div>

        {error !== null ? (
          <Alert type="error" showIcon role="alert" title={error} />
        ) : null}

        <Card title="Rules" aria-label="Rules">
          {loading ? (
            <PageSkeleton rows={4} label="Loading interception rules…" />
          ) : rules.length === 0 ? (
            <Paragraph type="secondary">No interception rules defined.</Paragraph>
          ) : (
            <Table<InterceptionRule>
              rowKey="id"
              aria-label="Interception rules"
              size="small"
              pagination={false}
              columns={columns}
              dataSource={rules}
            />
          )}
        </Card>

        <Row gutter={[24, 24]}>
          <Col xs={24} lg={12}>
            <Card
              title={editing === null ? 'Create rule' : 'Edit rule'}
              aria-label="Rule editor"
            >
              <Form<RuleFormValues>
                form={ruleForm}
                layout="vertical"
                onFinish={(values) => void handleSaveRule(values)}
                initialValues={{
                  matcherKind: 'ArgvPrefix',
                  action: 'Ask',
                  priority: 100,
                  enabled: true
                }}
              >
                <Form.Item
                  label="Name"
                  name="name"
                  rules={[{ required: true, message: 'Enter a rule name.' }]}
                >
                  <Input maxLength={200} />
                </Form.Item>
                <Form.Item label="Matcher" name="matcherKind">
                  <Select
                    aria-label="Matcher"
                    options={MATCHERS.map((matcher) => ({
                      value: matcher,
                      label:
                        matcher === 'ArgvPrefix'
                          ? 'ArgvPrefix (JSON array)'
                          : matcher
                    }))}
                  />
                </Form.Item>
                <Form.Item
                  label="Pattern"
                  name="pattern"
                  rules={[{ required: true, message: 'Enter a pattern.' }]}
                >
                  <Input placeholder='["git", "status"]' />
                </Form.Item>
                <Form.Item label="Action" name="action">
                  <Select
                    aria-label="Action"
                    options={ACTIONS.map((action) => ({
                      value: action,
                      label: action
                    }))}
                  />
                </Form.Item>
                <Form.Item label="Reason" name="reason">
                  <Input />
                </Form.Item>
                <Form.Item label="Priority" name="priority">
                  <InputNumber min={0} style={{ width: '100%' }} />
                </Form.Item>
                <Form.Item name="enabled" valuePropName="checked">
                  <Switch aria-label="Enabled" /> Enabled
                </Form.Item>
                <Space>
                  <Button type="primary" htmlType="submit" loading={busy}>
                    {editing === null ? 'Create rule' : 'Save rule'}
                  </Button>
                  {editing !== null ? (
                    <Button type="text" onClick={resetRuleForm}>
                      Cancel edit
                    </Button>
                  ) : null}
                </Space>
              </Form>
            </Card>
          </Col>

          <Col xs={24} lg={12}>
            <Card
              title="Test a command safely"
              aria-label="Test a command safely"
            >
              <Form<TestFormValues>
                form={testForm}
                layout="vertical"
                onFinish={(values) => void handleTest(values)}
                initialValues={{
                  matcherKind: 'ArgvPrefix',
                  pattern: '["git", "status"]',
                  command: 'git status --short'
                }}
              >
                <Form.Item label="Matcher" name="matcherKind">
                  <Select
                    aria-label="Matcher"
                    options={MATCHERS.map((matcher) => ({
                      value: matcher,
                      label: matcher
                    }))}
                  />
                </Form.Item>
                <Form.Item
                  label="Pattern"
                  name="pattern"
                  rules={[{ required: true, message: 'Enter a pattern to test.' }]}
                >
                  <Input />
                </Form.Item>
                <Form.Item
                  label="Command"
                  name="command"
                  rules={[{ required: true, message: 'Enter a command to test.' }]}
                >
                  <Input />
                </Form.Item>
                <Button loading={busy} htmlType="submit">
                  Evaluate
                </Button>
              </Form>
              {testResult !== null ? (
                <Alert
                  type={testResult.matched ? 'warning' : 'success'}
                  showIcon
                  role="status"
                  title={
                    testResult.matched
                      ? `Matched — ${testResult.reason}`
                      : `No match — ${testResult.reason}`
                  }
                  description={
                    testResult.autoAllowDenied
                      ? 'Auto-allow is denied for this match; human approval is required.'
                      : undefined
                  }
                  style={{ marginTop: 16 }}
                />
              ) : null}
            </Card>
          </Col>
        </Row>
      </Space>

      <ConfirmActionModal
        open={confirmDelete !== null}
        title="Delete interception rule"
        description={`Delete rule '${confirmDelete?.name ?? ''}'? Intercepted commands will no longer be gated by it.`}
        confirmLabel="Delete"
        destructive
        busy={busy}
        onConfirm={() => handleDelete()}
        onCancel={() => setConfirmDelete(null)}
      />
    </main>
  );
}
