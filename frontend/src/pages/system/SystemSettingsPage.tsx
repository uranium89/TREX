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
  Typography
} from 'antd';

import { ApiError } from '../../api/client';
import {
  checkSsrf,
  getSystemSettings,
  setSystemSettings
} from '../../api/system';
import type { SsrfCheckResult, SystemSettings } from '../../api/types';
import PageSkeleton from '../../components/common/PageSkeleton';

const { Title, Text, Paragraph } = Typography;

const NOISE_PROFILES = ['Quiet', 'Balanced', 'Aggressive'];

function loadErrorText(caught: unknown): string {
  if (caught instanceof ApiError && caught.status === 403) {
    return `403 Forbidden — ${caught.message} (an administrative capability is required.)`;
  }

  return caught instanceof Error ? caught.message : 'Settings could not be loaded.';
}

export default function SystemSettingsPage() {
  const { message } = App.useApp();
  const [form] = Form.useForm<SystemSettings>();
  const [loading, setLoading] = useState(true);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [statusMessage, setStatusMessage] = useState<string | null>(null);
  const [ssrfUrl, setSsrfUrl] = useState('https://hooks.example.com');
  const [ssrfResult, setSsrfResult] = useState<SsrfCheckResult | null>(null);

  const load = useCallback(
    async (signal?: AbortSignal) => {
      setLoading(true);
      setError(null);
      try {
        const settings = await getSystemSettings(signal);
        if (!signal?.aborted) {
          form.setFieldsValue(settings);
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
    [form]
  );

  useEffect(() => {
    const controller = new AbortController();
    void load(controller.signal);
    return () => controller.abort();
  }, [load]);

  async function handleSave(values: SystemSettings): Promise<void> {
    setBusy(true);
    setError(null);
    try {
      const saved = await setSystemSettings(values);
      form.setFieldsValue(saved);
      setStatusMessage('Settings saved.');
      message.success('Settings saved.');
    } catch (caught) {
      setError(
        caught instanceof Error ? caught.message : 'Settings could not be saved.'
      );
    } finally {
      setBusy(false);
    }
  }

  async function handleSsrfCheck(): Promise<void> {
    setBusy(true);
    setError(null);
    try {
      setSsrfResult(await checkSsrf(ssrfUrl));
    } catch (caught) {
      setError(
        caught instanceof Error ? caught.message : 'The SSRF self-check failed.'
      );
    } finally {
      setBusy(false);
    }
  }

  if (loading) {
    return (
      <main>
        <Title level={2}>System settings</Title>
        <PageSkeleton rows={5} label="Loading settings…" />
      </main>
    );
  }

  return (
    <main>
      <Space orientation="vertical" size="large" style={{ width: '100%' }}>
        <div>
          <Title level={2} style={{ margin: 0 }}>
            System settings
          </Title>
          <Paragraph type="secondary" style={{ marginBottom: 0 }}>
            Tenant defaults for execution, budgets, and retention. Changes apply to
            new work and never widen approved scope.
          </Paragraph>
        </div>

        {statusMessage !== null ? (
          <p role="status" aria-live="polite" className="sr-only">
            {statusMessage}
          </p>
        ) : null}
        {error !== null ? (
          <Alert type="error" showIcon role="alert" title={error} />
        ) : null}

        <Form<SystemSettings>
          form={form}
          layout="vertical"
          onFinish={(values) => void handleSave(values)}
          initialValues={{
            defaultMaxConcurrentWorkers: 4,
            noiseProfile: 'Balanced',
            defaultTaskTokenBudget: 200000,
            defaultTaskTurnBudget: 100,
            defaultIntentTokenBudget: 20000,
            defaultIntentTurnBudget: 10,
            defaultRetentionDays: 365
          }}
        >
          <Row gutter={[24, 24]}>
            <Col xs={24} lg={12}>
              <Card title="Execution concurrency" aria-label="Execution concurrency">
                <Form.Item
                  label="Maximum concurrent workers"
                  name="defaultMaxConcurrentWorkers"
                >
                  <InputNumber min={1} style={{ width: '100%' }} />
                </Form.Item>
                <Form.Item label="Target noise governor" name="noiseProfile">
                  <Select
                    aria-label="Target noise governor"
                    options={NOISE_PROFILES.map((profile) => ({
                      value: profile,
                      label: profile
                    }))}
                  />
                </Form.Item>
                <Text type="secondary">
                  Noise profiles bound how aggressively workers may probe; they
                  never override RoE scope.
                </Text>
              </Card>
            </Col>
            <Col xs={24} lg={12}>
              <Card title="Default budgets" aria-label="Default budgets">
                <Form.Item label="Task tokens" name="defaultTaskTokenBudget">
                  <InputNumber min={0} style={{ width: '100%' }} />
                </Form.Item>
                <Form.Item label="Task turns" name="defaultTaskTurnBudget">
                  <InputNumber min={0} style={{ width: '100%' }} />
                </Form.Item>
                <Form.Item
                  label="Intent tokens"
                  name="defaultIntentTokenBudget"
                >
                  <InputNumber min={0} style={{ width: '100%' }} />
                </Form.Item>
                <Form.Item label="Intent turns" name="defaultIntentTurnBudget">
                  <InputNumber min={0} style={{ width: '100%' }} />
                </Form.Item>
              </Card>
            </Col>
          </Row>

          <Row gutter={[24, 24]} style={{ marginTop: 24 }}>
            <Col xs={24} lg={12}>
              <Card
                title="Retention & legal holds"
                aria-label="Retention & legal holds"
              >
                <Form.Item
                  label="Default retention (days)"
                  name="defaultRetentionDays"
                >
                  <InputNumber min={1} style={{ width: '100%' }} />
                </Form.Item>
                <Text type="secondary">
                  Legal-hold coverage always wins over retention expiry.
                </Text>
              </Card>
            </Col>
            <Col xs={24} lg={12}>
              <Card
                title="Egress / SSRF verification"
                aria-label="Egress / SSRF verification"
              >
                <div>
                  <label htmlFor="ssrf-url">Outbound URL</label>
                  <Input
                    id="ssrf-url"
                    placeholder="https://hooks.example.com"
                    value={ssrfUrl}
                    onChange={(event) => setSsrfUrl(event.target.value)}
                  />
                </div>
                <Button
                  style={{ marginTop: 12 }}
                  loading={busy}
                  onClick={() => void handleSsrfCheck()}
                >
                  Run self-check
                </Button>
                {ssrfResult !== null ? (
                  <Alert
                    type={ssrfResult.allowed ? 'success' : 'error'}
                    showIcon
                    role="status"
                    title={`${ssrfResult.allowed ? 'Allowed' : 'Blocked'} — ${ssrfResult.detail}`}
                    style={{ marginTop: 12 }}
                  />
                ) : null}
              </Card>
            </Col>
          </Row>

          <Button
            type="primary"
            htmlType="submit"
            loading={busy}
            style={{ marginTop: 24 }}
          >
            Save settings
          </Button>
        </Form>
      </Space>
    </main>
  );
}
