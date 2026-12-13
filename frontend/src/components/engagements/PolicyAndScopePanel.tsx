import { useEffect, useState } from 'react';

import { Alert, Button, Card, Form, Input, Select, Space, Typography } from 'antd';

import { ACTION_CLASSES, APPROVAL_MODES } from '../../api/types';
import type {
  ActionClass,
  ActionPolicySummary,
  ApprovalMode,
  ScopeDecision
} from '../../api/types';

const { Paragraph, Text } = Typography;

type PolicyModes = Record<ActionClass, ApprovalMode>;

const DEFAULT_MODES: PolicyModes = {
  Passive: 'AutoAllow',
  ActiveRead: 'AutoAllow',
  ActiveIntrusive: 'RequireApproval',
  Destructive: 'RequireApproval'
};

interface ScopeFormValues {
  host: string;
  port: number;
}

interface PolicyAndScopePanelProps {
  policy: ActionPolicySummary | null;
  busy: boolean;
  onSavePolicy(modes: Record<string, ApprovalMode>): Promise<void>;
  onEvaluateScope(host: string, port: number): Promise<ScopeDecision>;
}

/** Action-policy editor plus the server-backed scope check tool. */
export default function PolicyAndScopePanel({
  policy,
  busy,
  onSavePolicy,
  onEvaluateScope
}: PolicyAndScopePanelProps) {
  const [modes, setModes] = useState<PolicyModes>(DEFAULT_MODES);
  const [scopeForm] = Form.useForm<ScopeFormValues>();
  const [decision, setDecision] = useState<ScopeDecision | null>(null);
  const [scopeError, setScopeError] = useState<string | null>(null);
  const [evaluating, setEvaluating] = useState(false);

  useEffect(() => {
    if (policy !== null) {
      const next = { ...DEFAULT_MODES };
      for (const actionClass of ACTION_CLASSES) {
        next[actionClass] = policy.modes[actionClass] ?? 'Forbid';
      }

      setModes(next);
    }
  }, [policy]);

  async function handleEvaluate(values: ScopeFormValues): Promise<void> {
    setEvaluating(true);
    setDecision(null);
    setScopeError(null);
    try {
      setDecision(await onEvaluateScope(values.host, values.port));
    } catch (caught) {
      setScopeError(
        caught instanceof Error ? caught.message : 'Scope evaluation failed.'
      );
    } finally {
      setEvaluating(false);
    }
  }

  return (
    <Space orientation="vertical" size="large" style={{ width: '100%' }}>
      <Card title="Action policy" aria-label="Action policy">
        <Paragraph type="secondary">
          {policy === null ? (
            'No policy configured. Actions will be denied.'
          ) : (
            <>
              Version {policy.version}, updated by {policy.updatedBy}
            </>
          )}
        </Paragraph>
        <Space orientation="vertical" size="middle" style={{ width: '100%' }}>
          {ACTION_CLASSES.map((actionClass) => (
            <div key={actionClass}>
              <label htmlFor={`policy-${actionClass}`}>{actionClass}</label>
              <Select
                id={`policy-${actionClass}`}
                aria-label={actionClass}
                value={modes[actionClass]}
                onChange={(value) =>
                  setModes((current) => ({ ...current, [actionClass]: value }))
                }
                options={APPROVAL_MODES.map((mode) => ({ value: mode, label: mode }))}
                style={{ width: '100%' }}
              />
            </div>
          ))}
          <Button
            type="primary"
            disabled={busy}
            onClick={() => void onSavePolicy(modes)}
          >
            Save policy
          </Button>
          <Text type="secondary" style={{ fontSize: 12 }}>
            Destructive actions always require individual human approval.
          </Text>
        </Space>
      </Card>

      <Card title="Check a target" aria-label="Check a target">
        <Form<ScopeFormValues>
          form={scopeForm}
          layout="vertical"
          onFinish={(values) => void handleEvaluate(values)}
          initialValues={{ port: 443 }}
        >
          <Form.Item
            label="Host or IP"
            name="host"
            rules={[{ required: true, message: 'Enter a host or IP.' }]}
          >
            <Input id="scope-host" />
          </Form.Item>
          <Form.Item
            label="Port"
            name="port"
            rules={[{ required: true, type: 'number', min: 1, max: 65535, message: 'Enter a port between 1 and 65535.' }]}
          >
            <Input id="scope-port" type="number" />
          </Form.Item>
          <Button type="default" htmlType="submit" loading={evaluating} disabled={busy}>
            Evaluate scope
          </Button>
        </Form>
        {scopeError !== null ? (
          <Alert
            style={{ marginTop: 16 }}
            type="error"
            showIcon
            role="alert"
            title={scopeError}
          />
        ) : null}
        {decision !== null ? (
          <Alert
            style={{ marginTop: 16 }}
            type={decision.isAllowed ? 'success' : 'error'}
            showIcon
            role="status"
            title={decision.isAllowed ? 'Allowed' : 'Denied'}
            description={
              <>
                <p>{decision.reason}</p>
                <Text type="secondary" style={{ fontSize: 12 }}>
                  Resolved: {decision.resolvedAddresses.join(', ')}
                </Text>
              </>
            }
          />
        ) : null}
      </Card>
    </Space>
  );
}
