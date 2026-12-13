import { useCallback, useEffect, useRef, useState } from 'react';

import {
  Alert,
  App,
  Button,
  Card,
  Form,
  Input,
  Modal,
  Space,
  Table,
  Tag,
  Typography
} from 'antd';

import {
  listCredentials,
  revealCredential,
  storeCredential
} from '../../../api/governance';
import type { CredentialListItem } from '../../../api/types';
import { useAuth } from '../../../auth/AuthContext';
import ConfirmActionModal from '../../common/ConfirmActionModal';
import PageSkeleton from '../../common/PageSkeleton';
import StatusBadge from '../../common/StatusBadge';
import { formatUtc } from '../../../lib/format';

const { Text } = Typography;

const REVEAL_TTL_MS = 30_000;

interface StoreFormValues {
  principal: string;
  targetService: string;
  credentialKind: string;
  sourceReference: string;
  secret: string;
}

/**
 * Credentials are masked by default. Reveals are explicit, audited by the API,
 * held only in ephemeral component state, auto-hidden after 30 seconds, and
 * cleared on unmount (leaving the tab). Nothing is persisted to browser storage.
 */
export default function CredentialsTab({
  engagementId
}: {
  engagementId: string;
}) {
  const { message } = App.useApp();
  const { session } = useAuth();
  const [form] = Form.useForm<StoreFormValues>();
  const [credentials, setCredentials] = useState<CredentialListItem[]>([]);
  const [revealed, setRevealed] = useState<Record<string, string>>({});
  const timersRef = useRef<Map<string, ReturnType<typeof setTimeout>>>(new Map());
  const [loading, setLoading] = useState(true);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [actionError, setActionError] = useState<string | null>(null);
  const [storeOpen, setStoreOpen] = useState(false);
  const [modalError, setModalError] = useState<string | null>(null);
  const [pendingReveal, setPendingReveal] = useState<CredentialListItem | null>(null);

  const canReveal = session?.capabilities.includes('ReadRawEvidence') ?? false;

  const clearReveal = useCallback((id: string) => {
    const timer = timersRef.current.get(id);
    if (timer !== undefined) {
      clearTimeout(timer);
      timersRef.current.delete(id);
    }

    setRevealed((current) => {
      if (!(id in current)) {
        return current;
      }

      const next = { ...current };
      delete next[id];
      return next;
    });
  }, []);

  // Clear every revealed secret and timer when leaving the tab/unmounting.
  useEffect(
    () => () => {
      for (const timer of timersRef.current.values()) {
        clearTimeout(timer);
      }

      timersRef.current.clear();
      setRevealed({});
    },
    []
  );

  const load = useCallback(
    async (signal?: AbortSignal) => {
      setLoading(true);
      setError(null);
      try {
        const result = await listCredentials(engagementId, signal);
        if (!signal?.aborted) {
          setCredentials(result);
        }
      } catch (caught) {
        if (!signal?.aborted) {
          setError(
            caught instanceof Error
              ? caught.message
              : 'Credentials could not be loaded.'
          );
        }
      } finally {
        if (!signal?.aborted) {
          setLoading(false);
        }
      }
    },
    [engagementId]
  );

  useEffect(() => {
    const controller = new AbortController();
    void load(controller.signal);
    return () => controller.abort();
  }, [load]);

  async function executeReveal(): Promise<void> {
    if (pendingReveal === null) {
      return;
    }

    const credential = pendingReveal;
    setBusy(true);
    setActionError(null);
    try {
      const secret = await revealCredential(credential.id);
      setRevealed((current) => ({ ...current, [credential.id]: secret }));
      const existing = timersRef.current.get(credential.id);
      if (existing !== undefined) {
        clearTimeout(existing);
      }

      timersRef.current.set(
        credential.id,
        setTimeout(() => clearReveal(credential.id), REVEAL_TTL_MS)
      );
      message.info('Credential revealed; it hides again after 30 seconds.');
    } catch (caught) {
      setActionError(
        caught instanceof Error ? caught.message : 'The credential could not be revealed.'
      );
    } finally {
      setBusy(false);
    }
  }

  async function handleStore(values: StoreFormValues): Promise<void> {
    setBusy(true);
    setModalError(null);
    try {
      await storeCredential(engagementId, {
        principal: values.principal,
        targetService: values.targetService,
        credentialKind: values.credentialKind,
        sourceReference: values.sourceReference,
        secret: values.secret
      });
      form.resetFields();
      setStoreOpen(false);
      message.success('Credential stored.');
      await load();
    } catch (caught) {
      setModalError(
        caught instanceof Error ? caught.message : 'The credential could not be stored.'
      );
    } finally {
      setBusy(false);
    }
  }

  return (
    <Space orientation="vertical" size="large" style={{ width: '100%' }}>
      <Space
        wrap
        style={{ display: 'flex', justifyContent: 'space-between', width: '100%' }}
      >
        <Space wrap>
          <Button onClick={() => void load()} disabled={loading}>
            Refresh
          </Button>
          <Button
            type="primary"
            onClick={() => {
              setModalError(null);
              setStoreOpen(true);
            }}
          >
            Add credential
          </Button>
        </Space>
        {!canReveal ? <Tag>Reveal requires ReadRawEvidence</Tag> : null}
      </Space>

      {loading ? (
        <PageSkeleton rows={4} label="Loading credentials…" />
      ) : error !== null ? (
        <Alert type="error" showIcon role="alert" title={error} />
      ) : credentials.length === 0 ? (
        <Alert
          type="info"
          showIcon
          title="No credentials recorded for this engagement."
        />
      ) : (
        <Card
          title="Engagement credentials"
          aria-label="Engagement credentials"
        >
          <Text type="secondary">
            Secrets are encrypted at rest and masked by default; reveals are ephemeral
            and audited.
          </Text>
          <Table<CredentialListItem>
            rowKey="id"
            aria-label="Engagement credentials (masked)"
            size="small"
            pagination={false}
            dataSource={credentials}
            columns={[
              {
                title: 'Principal',
                dataIndex: 'principal',
                key: 'principal'
              },
              {
                title: 'Target service',
                dataIndex: 'targetService',
                key: 'targetService'
              },
              {
                title: 'Kind',
                dataIndex: 'credentialKind',
                key: 'credentialKind',
                render: (value: string) => <StatusBadge status={value} />
              },
              {
                title: 'Source',
                dataIndex: 'sourceReference',
                key: 'sourceReference'
              },
              {
                title: 'Secret',
                key: 'secret',
                render: (_value: unknown, credential) => (
                  <span>
                    <Text code style={{ fontSize: 12 }}>
                      {revealed[credential.id] ?? credential.maskedPreview}
                    </Text>{' '}
                    {revealed[credential.id] !== undefined ? (
                      <Button
                        size="small"
                        type="link"
                        onClick={() => clearReveal(credential.id)}
                      >
                        Hide
                      </Button>
                    ) : null}
                  </span>
                )
              },
              {
                title: 'Discovered (UTC)',
                dataIndex: 'discoveredAtUtc',
                key: 'discoveredAtUtc',
                render: (value: string) => formatUtc(value)
              },
              {
                title: 'Action',
                key: 'actions',
                render: (_value: unknown, credential) =>
                  canReveal ? (
                    <Button
                      size="small"
                      disabled={busy}
                      onClick={() => setPendingReveal(credential)}
                    >
                      Reveal (Audited)
                    </Button>
                  ) : (
                    <Tag>Masked</Tag>
                  )
              }
            ]}
          />
        </Card>
      )}

      {actionError !== null ? (
        <Alert type="error" showIcon role="alert" title={actionError} />
      ) : null}

      <Modal
        title="Add credential"
        open={storeOpen}
        onCancel={() => setStoreOpen(false)}
        footer={null}
        destroyOnHidden
      >
        <Text type="secondary">
          The secret is encrypted at rest and masked in every list response.
        </Text>
        {modalError !== null ? (
          <Alert
            type="error"
            showIcon
            role="alert"
            title={modalError}
            style={{ margin: '16px 0' }}
          />
        ) : null}
        <Form<StoreFormValues>
          form={form}
          layout="vertical"
          onFinish={(values) => void handleStore(values)}
          initialValues={{ credentialKind: 'Password' }}
          style={{ marginTop: 16 }}
        >
          <Form.Item
            label="Principal"
            name="principal"
            rules={[{ required: true, message: 'Enter the principal.' }]}
          >
            <Input maxLength={300} />
          </Form.Item>
          <Form.Item
            label="Target service"
            name="targetService"
            rules={[{ required: true, message: 'Enter the target service.' }]}
          >
            <Input maxLength={300} />
          </Form.Item>
          <Form.Item label="Kind" name="credentialKind">
            <Input maxLength={60} />
          </Form.Item>
          <Form.Item label="Source reference" name="sourceReference">
            <Input maxLength={500} />
          </Form.Item>
          <Form.Item
            label="Secret"
            name="secret"
            rules={[{ required: true, message: 'Enter the secret.' }]}
          >
            <Input.Password autoComplete="off" />
          </Form.Item>
          <Space>
            <Button onClick={() => setStoreOpen(false)}>Cancel</Button>
            <Button type="primary" htmlType="submit" loading={busy}>
              Store credential
            </Button>
          </Space>
        </Form>
      </Modal>

      <ConfirmActionModal
        open={pendingReveal !== null}
        title="Reveal credential secret?"
        description="Revealing a credential writes an audited access entry and displays the secret in memory only for 30 seconds."
        confirmLabel="Confirm reveal"
        busy={busy}
        onConfirm={() => executeReveal()}
        onCancel={() => setPendingReveal(null)}
      />
    </Space>
  );
}
