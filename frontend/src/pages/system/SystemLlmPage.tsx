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
  Select,
  Space,
  Switch,
  Tabs,
  Tag,
  Typography
} from 'antd';

import { ApiError } from '../../api/client';
import {
  activateLlmProfile,
  createLlmProfile,
  deleteLlmProfile,
  getLlmRetryPolicy,
  getPiBridgeStatus,
  listLlmProfiles,
  setLlmRetryPolicy
} from '../../api/system';
import type { LlmProfile, LlmRetryPolicy, PiBridgeStatus } from '../../api/types';
import ConfirmActionModal from '../../components/common/ConfirmActionModal';
import PageSkeleton from '../../components/common/PageSkeleton';
import StatusBadge from '../../components/common/StatusBadge';

const { Title, Text, Paragraph } = Typography;

interface CreateProfileValues {
  name: string;
  providerKind: string;
  modelId: string;
  baseUrl?: string;
  apiKey?: string;
  priority: number;
  requestsPerMinute: number;
  requestsPerSecond: number;
  thinkingMode: string;
}

interface RetryValues {
  maxRetries: number;
  baseDelayMs: number;
  maxDelayMs: number;
  circuitBreakSeconds: number;
  poolFailoverEnabled: boolean;
}

const PROVIDER_OPTIONS = [
  { value: 'Pi', label: 'Pi Harness (No API Key)' },
  { value: 'OpenAi', label: 'OpenAI' },
  { value: 'Anthropic', label: 'Anthropic' },
  { value: 'AzureOpenAi', label: 'Azure OpenAI' },
  { value: 'Ollama', label: 'Ollama' },
  { value: 'OpenAiCompatible', label: 'OpenAI compatible' }
];

const PI_THINKING_MODES = ['auto', 'off', 'minimal', 'low', 'medium', 'high', 'xhigh'];

function loadErrorText(caught: unknown): string {
  if (caught instanceof ApiError && caught.status === 403) {
    return `403 Forbidden — ${caught.message} (an administrative capability is required.)`;
  }

  return caught instanceof Error ? caught.message : 'LLM profiles could not be loaded.';
}

export default function SystemLlmPage() {
  const { message } = App.useApp();
  const [profileForm] = Form.useForm<CreateProfileValues>();
  const [retryForm] = Form.useForm<RetryValues>();
  const [profiles, setProfiles] = useState<LlmProfile[]>([]);
  const [retry, setRetry] = useState<LlmRetryPolicy | null>(null);
  const [piStatus, setPiStatus] = useState<PiBridgeStatus | null>(null);
  const [tab, setTab] = useState('profiles');
  const [loading, setLoading] = useState(true);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [createOpen, setCreateOpen] = useState(false);
  const [createPresetPi, setCreatePresetPi] = useState(false);
  const [confirmDelete, setConfirmDelete] = useState<LlmProfile | null>(null);
  const providerKind = Form.useWatch('providerKind', profileForm);
  const isPiProfile = providerKind === 'Pi';

  const load = useCallback(
    async (signal?: AbortSignal) => {
      setLoading(true);
      setError(null);
      try {
        const [loadedProfiles, loadedRetry, loadedPiStatus] = await Promise.all([
          listLlmProfiles(signal),
          getLlmRetryPolicy(signal),
          // The Pi status endpoint is optional: an older API or a disabled
          // bridge must never break profile management.
          getPiBridgeStatus(signal).catch(() => null)
        ]);
        if (!signal?.aborted) {
          setProfiles(loadedProfiles);
          setRetry(loadedRetry);
          setPiStatus(loadedPiStatus);
          retryForm.setFieldsValue(loadedRetry);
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
    [retryForm]
  );

  useEffect(() => {
    const controller = new AbortController();
    void load(controller.signal);
    return () => controller.abort();
  }, [load]);

  function openCreate(kind?: string): void {
    setCreatePresetPi(kind === 'Pi');
    setCreateOpen(true);
  }

  async function handleCreate(values: CreateProfileValues): Promise<void> {
    setBusy(true);
    setError(null);
    try {
      const isPi = values.providerKind === 'Pi';
      await createLlmProfile({
        name: values.name,
        providerKind: values.providerKind,
        modelId: values.modelId,
        baseUrl: values.baseUrl?.trim() ? values.baseUrl.trim() : null,
        apiKey: isPi || !values.apiKey?.trim() ? null : values.apiKey,
        requestsPerMinute: values.requestsPerMinute,
        requestsPerSecond: values.requestsPerSecond,
        priority: values.priority,
        thinkingMode: values.thinkingMode
      });
      profileForm.resetFields();
      setCreateOpen(false);
      message.success('LLM profile created.');
      await load();
    } catch (caught) {
      setError(
        caught instanceof Error ? caught.message : 'The profile could not be created.'
      );
    } finally {
      setBusy(false);
    }
  }

  async function handleActivate(profile: LlmProfile): Promise<void> {
    setBusy(true);
    setError(null);
    try {
      await activateLlmProfile(profile.id);
      message.success('Profile set as active default.');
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
      await deleteLlmProfile(confirmDelete.id);
      message.success('LLM profile deleted.');
      await load();
    } catch (caught) {
      setError(loadErrorText(caught));
    } finally {
      setBusy(false);
    }
  }

  async function handleSaveRetry(values: RetryValues): Promise<void> {
    setBusy(true);
    setError(null);
    try {
      const saved = await setLlmRetryPolicy(values);
      setRetry(saved);
      message.success('Retry policy saved.');
    } catch (caught) {
      setError(
        caught instanceof Error ? caught.message : 'The retry policy could not be saved.'
      );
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
            LLM
          </Title>
          <Space wrap>
            <Button type="primary" onClick={() => openCreate()}>
              + Create profile
            </Button>
            <Button onClick={() => void load()} disabled={loading}>
              Refresh
            </Button>
          </Space>
        </div>

        {error !== null ? (
          <Alert type="error" showIcon role="alert" title={error} />
        ) : null}

        <Tabs
          activeKey={tab}
          onChange={setTab}
          items={[
            {
              key: 'profiles',
              label: 'Model profiles',
              children: loading ? (
                <PageSkeleton rows={4} label="Loading profiles…" />
              ) : (
                <Space orientation="vertical" size="middle" style={{ width: '100%' }}>
                  <Card
                    size="small"
                    title="Pi Harness Status"
                    aria-label="Pi harness status"
                  >
                    {piStatus === null ? (
                      <Text type="secondary">Pi bridge status is unavailable.</Text>
                    ) : (
                      <Space orientation="vertical" size="small">
                        <Space wrap>
                          <Tag
                            color={
                              piStatus.reachable
                                ? 'success'
                                : piStatus.configured
                                  ? 'warning'
                                  : 'default'
                            }
                          >
                            {piStatus.reachable
                              ? 'Connected'
                              : piStatus.configured
                                ? 'Offline'
                                : 'Disabled'}
                          </Tag>
                          {piStatus.piVersion ? (
                            <Text type="secondary">Pi {piStatus.piVersion}</Text>
                          ) : null}
                          {piStatus.authenticatedProviders.map((provider) => (
                            <Tag key={provider}>{provider}</Tag>
                          ))}
                        </Space>
                        {piStatus.diagnostic ? (
                          <Text type="secondary">{piStatus.diagnostic}</Text>
                        ) : null}
                        <Button onClick={() => openCreate('Pi')}>
                          Use Pi Harness (No API Key)
                        </Button>
                      </Space>
                    )}
                  </Card>
                  {profiles.length === 0 ? (
                    <Alert
                      type="info"
                      showIcon
                      title="No LLM profiles configured."
                    />
                  ) : (
                    <Row gutter={[16, 16]}>
                  {profiles.map((profile) => (
                    <Col key={profile.id} xs={24} md={12} xl={8}>
                      <Card
                        title={profile.name}
                        extra={
                          <Space wrap size={4}>
                            <Tag>{profile.providerKind}</Tag>
                            <StatusBadge
                              status={profile.circuitOpen ? 'Denied' : 'Active'}
                              label={profile.circuitOpen ? 'Tripped' : 'Healthy'}
                            />
                            {profile.isActiveDefault ? (
                              <Tag color="success">Active</Tag>
                            ) : null}
                          </Space>
                        }
                      >
                        <Paragraph type="secondary" style={{ fontSize: 12 }}>
                          {profile.modelId} ·{' '}
                          {profile.providerKind === 'Pi'
                            ? 'Pi Harness (OAuth/Local)'
                            : `...${profile.keySuffix}`}{' '}
                          · {profile.requestsPerSecond}/s ·{' '}
                          {profile.requestsPerMinute}/min · Priority{' '}
                          {profile.priority}
                        </Paragraph>
                        <Paragraph type="secondary" style={{ fontSize: 12 }}>
                          Thinking: {profile.thinkingMode} · Failures{' '}
                          {profile.failureCount}
                        </Paragraph>
                        <Text type="secondary" style={{ fontSize: 12 }}>
                          Stored provider keys are never shown; edits submit a
                          replacement secret only.
                        </Text>
                        <Space wrap style={{ marginTop: 12 }}>
                          {!profile.isActiveDefault ? (
                            <Button
                              size="small"
                              disabled={busy}
                              onClick={() => void handleActivate(profile)}
                            >
                              Set as active
                            </Button>
                          ) : null}
                          <Button
                            danger
                            size="small"
                            disabled={busy}
                            onClick={() => setConfirmDelete(profile)}
                          >
                            Delete
                          </Button>
                        </Space>
                      </Card>
                    </Col>
                  ))}
                    </Row>
                  )}
                </Space>
              )
            },
            {
              key: 'retry',
              label: 'Retry & backoff',
              children: (
                <Card aria-label="Retry policy">
                  {retry === null ? (
                    <Text type="secondary">Loading retry policy…</Text>
                  ) : (
                    <Form<RetryValues>
                      form={retryForm}
                      layout="vertical"
                      onFinish={(values) => void handleSaveRetry(values)}
                    >
                      <Form.Item label="Max retries" name="maxRetries">
                        <Input type="number" min={0} />
                      </Form.Item>
                      <Form.Item label="Base delay (ms)" name="baseDelayMs">
                        <Input type="number" min={0} />
                      </Form.Item>
                      <Form.Item label="Max delay (ms)" name="maxDelayMs">
                        <Input type="number" min={0} />
                      </Form.Item>
                      <Form.Item
                        label="Circuit break (s)"
                        name="circuitBreakSeconds"
                      >
                        <Input type="number" min={0} />
                      </Form.Item>
                      <Form.Item name="poolFailoverEnabled" valuePropName="checked">
                        <Switch aria-label="Pool failover enabled" /> Pool
                        failover enabled
                      </Form.Item>
                      <Button type="primary" htmlType="submit" loading={busy}>
                        Save
                      </Button>
                    </Form>
                  )}
                </Card>
              )
            }
          ]}
        />
      </Space>

      <Modal
        title="Create LLM profile"
        open={createOpen}
        onCancel={() => setCreateOpen(false)}
        footer={null}
        destroyOnHidden
        width={640}
      >
        <Form<CreateProfileValues>
          form={profileForm}
          layout="vertical"
          onFinish={(values) => void handleCreate(values)}
          initialValues={{
            priority: 100,
            requestsPerMinute: 60,
            requestsPerSecond: 1,
            thinkingMode: 'auto',
            ...(createPresetPi
              ? { providerKind: 'Pi', modelId: 'auto' }
              : {})
          }}
        >
          <Form.Item
            label="Name"
            name="name"
            rules={[{ required: true, message: 'Enter a profile name.' }]}
          >
            <Input maxLength={200} />
          </Form.Item>
          <Form.Item
            label="Provider"
            name="providerKind"
            rules={[{ required: true, message: 'Select the provider kind.' }]}
          >
            <Select options={PROVIDER_OPTIONS} placeholder="Select a provider" />
          </Form.Item>
          <Form.Item
            label="Model"
            name="modelId"
            rules={[{ required: true, message: 'Enter the model ID.' }]}
          >
            {isPiProfile ? (
              <Select
                showSearch
                optionFilterProp="label"
                options={[
                  { value: 'auto', label: 'auto (Pi default)' },
                  ...(piStatus?.availableModels ?? [])
                    .filter((model) => model.modelId !== 'auto')
                    .map((model) => ({
                      value: model.modelId,
                      label: `${model.displayName} (${model.provider})${
                        model.authenticated ? '' : ' - not authenticated'
                      }`
                    }))
                ]}
              />
            ) : (
              <Input />
            )}
          </Form.Item>
          {isPiProfile ? (
            <Alert
              type="info"
              showIcon
              style={{ marginBottom: 16 }}
              title="Authenticated via Pi harness (~/.pi/agent/auth.json); no API key needed."
            />
          ) : (
            <>
              <Form.Item label="Base URL (optional)" name="baseUrl">
                <Input />
              </Form.Item>
              <Form.Item label="API key" name="apiKey">
                <Input.Password autoComplete="off" />
              </Form.Item>
            </>
          )}
          <Form.Item label="Priority" name="priority">
            <Input type="number" />
          </Form.Item>
          <Form.Item label="Requests/min" name="requestsPerMinute">
            <Input type="number" min={1} />
          </Form.Item>
          <Form.Item label="Requests/sec" name="requestsPerSecond">
            <Input type="number" min={1} />
          </Form.Item>
          <Form.Item label="Thinking mode" name="thinkingMode">
            {isPiProfile ? (
              <Select
                options={PI_THINKING_MODES.map((mode) => ({ value: mode, label: mode }))}
              />
            ) : (
              <Input />
            )}
          </Form.Item>
          <Space>
            <Button onClick={() => setCreateOpen(false)}>Cancel</Button>
            <Button type="primary" htmlType="submit" loading={busy}>
              Create
            </Button>
          </Space>
        </Form>
      </Modal>

      <ConfirmActionModal
        open={confirmDelete !== null}
        title="Delete LLM profile"
        description={`Delete profile '${confirmDelete?.name ?? ''}'? Workers using it will lose that model route.`}
        confirmLabel="Delete"
        destructive
        busy={busy}
        onConfirm={() => handleDelete()}
        onCancel={() => setConfirmDelete(null)}
      />
    </main>
  );
}
