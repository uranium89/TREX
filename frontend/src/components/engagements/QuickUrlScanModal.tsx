import { useMemo, useState } from 'react';

import {
  Alert,
  App,
  Checkbox,
  Form,
  Input,
  Modal,
  Radio,
  Space,
  Tag,
  Typography
} from 'antd';

import { ApiError } from '../../api/client';
import { createUrlEngagement, transitionEngagement } from '../../api/governance';
import type { WebAssessmentProfile } from '../../api/types';

const { Paragraph, Text } = Typography;

interface QuickUrlScanValues {
  targetUrl: string;
  name?: string;
  profile: WebAssessmentProfile;
  authorizingParty: string;
  validFrom: string;
  validUntil: string;
  documentHash: string;
  signatureMetadata: string;
  includeSubdomains?: boolean;
  submitForApproval?: boolean;
}

interface ParsedTarget {
  protocol: string;
  host: string;
  port: number;
}

function parseTargetUrl(value: string): ParsedTarget | null {
  if (value.trim().length === 0) {
    return null;
  }

  try {
    const url = new URL(value.trim());
    if (url.protocol !== 'http:' && url.protocol !== 'https:') {
      return null;
    }

    if (url.username || url.password) {
      return null;
    }

    const protocol = url.protocol.replace(':', '');
    return {
      protocol,
      host: url.hostname,
      port: url.port ? Number(url.port) : protocol === 'https' ? 443 : 80
    };
  } catch {
    return null;
  }
}

function localDateTime(offsetMillis: number): string {
  const date = new Date(Date.now() + offsetMillis);
  const pad = (value: number): string => String(value).padStart(2, '0');
  return `${date.getFullYear()}-${pad(date.getMonth() + 1)}-${pad(date.getDate())}T${pad(
    date.getHours()
  )}:${pad(date.getMinutes())}`;
}

export default function QuickUrlScanModal({
  open,
  onClose,
  onCreated
}: {
  open: boolean;
  onClose: () => void;
  onCreated: (engagementId: string) => void;
}) {
  const { message } = App.useApp();
  const [form] = Form.useForm<QuickUrlScanValues>();
  const [submitting, setSubmitting] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [hashBusy, setHashBusy] = useState(false);
  const targetUrl = Form.useWatch('targetUrl', form) ?? '';
  const preview = useMemo(() => parseTargetUrl(targetUrl), [targetUrl]);

  async function hashFile(file: File): Promise<void> {
    setHashBusy(true);
    setError(null);
    try {
      if (!window.crypto?.subtle) {
        throw new Error('Web Crypto is unavailable in this browser.');
      }

      const digest = await window.crypto.subtle.digest('SHA-256', await file.arrayBuffer());
      const hex = Array.from(new Uint8Array(digest))
        .map((byte) => byte.toString(16).padStart(2, '0'))
        .join('');
      form.setFieldValue('documentHash', hex);
      message.success('SHA-256 computed locally; the document was not uploaded.');
    } catch (caught) {
      setError(caught instanceof Error ? caught.message : 'The file hash could not be computed.');
    } finally {
      setHashBusy(false);
    }
  }

  async function handleFinish(values: QuickUrlScanValues): Promise<void> {
    setSubmitting(true);
    setError(null);
    try {
      const created = await createUrlEngagement({
        targetUrl: values.targetUrl.trim(),
        name: values.name?.trim() ? values.name.trim() : null,
        authorizingParty: values.authorizingParty.trim(),
        documentHash: values.documentHash.trim(),
        signatureMetadata: values.signatureMetadata.trim(),
        validFromUtc: new Date(values.validFrom).toISOString(),
        validUntilUtc: new Date(values.validUntil).toISOString(),
        timeZoneId: 'UTC',
        profile: values.profile,
        includeSubdomains: values.includeSubdomains ?? false
      });
      if (values.submitForApproval) {
        await transitionEngagement(created.engagement.id, 'submit');
      }

      message.success(
        `Draft web assessment for ${created.targetHost}:${created.targetPort} created.`
      );
      form.resetFields();
      onClose();
      onCreated(created.engagement.id);
    } catch (caught) {
      setError(
        caught instanceof ApiError
          ? `${caught.message}${caught.status === 409 ? ' Reload the task to reconcile server state.' : ''}`
          : caught instanceof Error
            ? caught.message
            : 'The web assessment could not be created.'
      );
    } finally {
      setSubmitting(false);
    }
  }

  return (
    <Modal
      title="Scan Website URL"
      open={open}
      onCancel={() => {
        if (!submitting) {
          onClose();
        }
      }}
      onOk={() => void form.submit()}
      okText={submitting ? 'Creating…' : 'Create draft assessment'}
      okButtonProps={{ loading: submitting }}
      cancelButtonProps={{ disabled: submitting }}
      destroyOnHidden
      width={720}
    >
      <Paragraph type="secondary">
        A Draft task and a tightly scoped Draft Rules of Engagement are created. A second
        authorized reviewer must approve both before any scan starts. Entering a URL does not
        authorize scanning a third-party site.
      </Paragraph>
      {error !== null ? (
        <Alert
          type="error"
          showIcon
          role="alert"
          title={error}
          style={{ marginBottom: 16 }}
        />
      ) : null}
      <Form
        form={form}
        layout="vertical"
        initialValues={{
          profile: 'StandardWebAssessment',
          validFrom: localDateTime(0),
          validUntil: localDateTime(2 * 60 * 60 * 1000)
        }}
        onFinish={(values) => void handleFinish(values)}
      >
        <Form.Item
          label="Target URL"
          name="targetUrl"
          rules={[
            { required: true, message: 'Enter the authorized target URL.' },
            {
              validator: async (_rule, value: string) => {
                if (value && parseTargetUrl(value) === null) {
                  throw new Error('Enter an absolute http(s) URL without credentials.');
                }
              }
            }
          ]}
          extra="Server scope engine enforces exact host/port allowlist."
        >
          <Input
            id="quick-url-target"
            placeholder="https://example.com or http://thaotinvu.com/"
            autoComplete="off"
            maxLength={2048}
          />
        </Form.Item>
        {preview !== null ? (
          <Space wrap style={{ marginBottom: 16 }} aria-live="polite">
            <Tag color="blue">Protocol: {preview.protocol}</Tag>
            <Tag color="geekblue">Host: {preview.host}</Tag>
            <Tag color="purple">Port: {preview.port}</Tag>
          </Space>
        ) : null}

        <Form.Item label="Task name (optional)" name="name">
          <Input id="quick-url-name" maxLength={200} autoComplete="off" />
        </Form.Item>

        <Form.Item label="Assessment profile" name="profile">
          <Radio.Group>
            <Radio.Button value="PassiveRecon">Passive Recon Only</Radio.Button>
            <Radio.Button value="StandardWebAssessment">Standard Web Assessment</Radio.Button>
          </Radio.Group>
        </Form.Item>
        <Paragraph type="secondary" style={{ marginTop: -8 }}>
          Passive recon inspects headers, TLS, and passive checks. Standard adds bounded
          same-origin crawling. Intrusive and destructive actions are never enabled here.
        </Paragraph>

        <Form.Item
          label="Authorizing party"
          name="authorizingParty"
          rules={[{ required: true, message: 'Name the party that authorized this assessment.' }]}
        >
          <Input id="quick-url-authorizing-party" maxLength={300} autoComplete="off" />
        </Form.Item>

        <Space size="middle" wrap>
          <Form.Item
            label="Valid from (UTC)"
            name="validFrom"
            rules={[{ required: true, message: 'Set the authorization start.' }]}
          >
            <Input id="quick-url-valid-from" type="datetime-local" />
          </Form.Item>
          <Form.Item
            label="Valid until (UTC)"
            name="validUntil"
            rules={[{ required: true, message: 'Set the authorization end.' }]}
          >
            <Input id="quick-url-valid-until" type="datetime-local" />
          </Form.Item>
        </Space>

        <Form.Item
          label="Authorization document SHA-256"
          name="documentHash"
          rules={[
            { required: true, message: 'Enter or compute the authorization hash.' },
            {
              pattern: /^[0-9a-fA-F]{64}$/,
              message: 'Enter a 64-character SHA-256 hex digest.'
            }
          ]}
        >
          <Input id="quick-url-document-hash" maxLength={64} autoComplete="off" />
        </Form.Item>
        <Form.Item label="Compute SHA-256 from local authorization file">
          <input
            id="quick-url-document-file"
            type="file"
            aria-label="Authorization document file"
            disabled={hashBusy}
            onChange={(event) => {
              const file = event.target.files?.[0];
              if (file) {
                void hashFile(file);
              }

              event.target.value = '';
            }}
          />
          <Text type="secondary" style={{ display: 'block', fontSize: 12 }}>
            The document is read in memory and never uploaded.
          </Text>
        </Form.Item>

        <Form.Item
          label="Signature reference"
          name="signatureMetadata"
          rules={[{ required: true, message: 'Record the signature reference.' }]}
        >
          <Input id="quick-url-signature" maxLength={2000} autoComplete="off" />
        </Form.Item>

        <Form.Item name="includeSubdomains" valuePropName="checked">
          <Checkbox>Include subdomains of the target host in scope</Checkbox>
        </Form.Item>

        <Form.Item name="submitForApproval" valuePropName="checked">
          <Checkbox>Submit for approval immediately after creating Draft</Checkbox>
        </Form.Item>
      </Form>
    </Modal>
  );
}
