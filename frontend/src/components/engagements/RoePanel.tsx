import { useState } from 'react';

import {
  Alert,
  Button,
  Card,
  Checkbox,
  Descriptions,
  Form,
  Input,
  InputNumber,
  Space,
  Table,
  Tag,
  Typography
} from 'antd';
import type { ColumnsType } from 'antd/es/table';

import { ACTION_CLASSES } from '../../api/types';
import type { ActionClass, CreateRoeRequest, RoeSummary } from '../../api/types';
import StatusBadge from '../common/StatusBadge';
import { formatUtc } from '../../lib/format';

const { Title, Text, Paragraph } = Typography;

interface RoeFormValues {
  authorizingParty: string;
  documentHash: string;
  signatureMetadata: string;
  validFrom: string;
  validUntil: string;
  timeZoneId: string;
  allowRules: string;
  denyRules: string;
  permittedActionClasses: ActionClass[];
  rateName: string;
  rateMaxActions: number;
  rateWindowSeconds: number;
}

function localUtcString(date: Date): string {
  return date.toISOString().slice(0, 16);
}

function splitPatterns(value: string): string[] {
  return value
    .split(/[,\n\r;]/)
    .map((part) => part.trim())
    .filter((part) => part.length > 0);
}

interface RoePanelProps {
  approvedRoe: RoeSummary | null;
  roes: RoeSummary[];
  currentSubject: string | null;
  busy: boolean;
  onApprove(version: number): Promise<void>;
  onCreate(request: CreateRoeRequest): Promise<void>;
}

/**
 * Rules of Engagement panel: the approved RoE is strictly read-only,
 * amendments are new drafts, and self-approval affordances are hidden
 * (the API enforces separation of duties regardless).
 */
export default function RoePanel({
  approvedRoe,
  roes,
  currentSubject,
  busy,
  onApprove,
  onCreate
}: RoePanelProps) {
  const [form] = Form.useForm<RoeFormValues>();
  const [submitting, setSubmitting] = useState(false);

  async function handleCreate(values: RoeFormValues): Promise<void> {
    setSubmitting(true);
    try {
      await onCreate({
        authorizingParty: values.authorizingParty,
        documentHash: values.documentHash,
        signatureMetadata: values.signatureMetadata,
        validFromUtc: new Date(`${values.validFrom}:00Z`).toISOString(),
        validUntilUtc: new Date(`${values.validUntil}:00Z`).toISOString(),
        timeZoneId: values.timeZoneId,
        allowRules: splitPatterns(values.allowRules),
        denyRules: splitPatterns(values.denyRules),
        permittedActionClasses: values.permittedActionClasses,
        rateLimits: [
          {
            name: values.rateName,
            maxActions: values.rateMaxActions,
            windowSeconds: values.rateWindowSeconds
          }
        ]
      });
    } finally {
      setSubmitting(false);
    }
  }

  const versionColumns: ColumnsType<RoeSummary> = [
    {
      title: 'Version',
      dataIndex: 'version',
      key: 'version',
      render: (value: number) => `v${value}`
    },
    {
      title: 'Status',
      dataIndex: 'status',
      key: 'status',
      render: (value: string) => <StatusBadge status={value} />
    },
    {
      title: 'Window',
      key: 'window',
      render: (_value: unknown, roe) =>
        `${formatUtc(roe.validFromUtc)} – ${formatUtc(roe.validUntilUtc)}`
    },
    {
      title: 'Action',
      key: 'actions',
      render: (_value: unknown, roe) => {
        if (roe.status !== 'Draft') {
          return null;
        }

        if (currentSubject !== null && roe.createdBy === currentSubject) {
          return <Tag>You cannot approve your own RoE.</Tag>;
        }

        return (
          <Button
            size="small"
            disabled={busy}
            onClick={() => void onApprove(roe.version)}
          >
            Approve
          </Button>
        );
      }
    }
  ];

  return (
    <Space orientation="vertical" size="large" style={{ width: '100%' }}>
      <Card title="Rules of Engagement" aria-label="Rules of Engagement">
        <Paragraph type="secondary">
          Approved RoE records are immutable and read-only.
        </Paragraph>
        {approvedRoe === null ? (
          <Alert
            type="info"
            showIcon
            title="No approved RoE is current. Work cannot start."
          />
        ) : (
          <div>
            <Space style={{ width: '100%', justifyContent: 'space-between' }}>
              <Text strong>
                Approved v{approvedRoe.version} — {approvedRoe.authorizingParty}
              </Text>
              <Tag color="success">Read-only</Tag>
            </Space>
            <Paragraph type="secondary" style={{ fontSize: 12 }}>
              Window {formatUtc(approvedRoe.validFromUtc)} to{' '}
              {formatUtc(approvedRoe.validUntilUtc)} ({approvedRoe.timeZoneId})
            </Paragraph>
            <Descriptions title="Target scope" column={1} size="small">
              {approvedRoe.allowRules.map((rule) => (
                <Descriptions.Item key={`allow-${rule}`} label="Allow">
                  <Text code>{rule}</Text>
                </Descriptions.Item>
              ))}
              {approvedRoe.denyRules.map((rule) => (
                <Descriptions.Item key={`deny-${rule}`} label="Deny">
                  <Text code>{rule}</Text>
                </Descriptions.Item>
              ))}
            </Descriptions>
            <Descriptions title="Permitted action classes" column={1} size="small">
              <Descriptions.Item label="Classes">
                {approvedRoe.permittedActionClasses.join(', ')}
              </Descriptions.Item>
            </Descriptions>
            <Descriptions title="Rate limits" column={1} size="small">
              {approvedRoe.rateLimits.map((limit) => (
                <Descriptions.Item key={limit.name} label={limit.name}>
                  {limit.maxActions} / {limit.window}
                </Descriptions.Item>
              ))}
            </Descriptions>
          </div>
        )}

        <Title level={5}>Version history</Title>
        {roes.length === 0 ? (
          <Text type="secondary">No RoE drafts yet.</Text>
        ) : (
          <Table<RoeSummary>
            rowKey="id"
            aria-label="RoE versions"
            size="small"
            pagination={false}
            columns={versionColumns}
            dataSource={roes}
          />
        )}
      </Card>

      <Card title="Create an RoE draft" aria-label="Create an RoE draft">
        <Paragraph type="secondary">
          A draft is not authorization. It must be reviewed and approved by another
          human before work can start. Approved versions are immutable; amendments
          create a new version.
        </Paragraph>
        <Form<RoeFormValues>
          form={form}
          layout="vertical"
          onFinish={(values) => void handleCreate(values)}
          initialValues={{
            validFrom: localUtcString(new Date(Date.now() - 3600_000)),
            validUntil: localUtcString(new Date(Date.now() + 24 * 3600_000)),
            timeZoneId: 'UTC',
            allowRules: 'app.lab.example',
            denyRules: 'admin.lab.example',
            permittedActionClasses: ['Passive', 'ActiveRead'],
            rateName: 'actions',
            rateMaxActions: 30,
            rateWindowSeconds: 60
          }}
        >
          <Form.Item
            label="Authorizing party"
            name="authorizingParty"
            rules={[{ required: true, message: 'Enter the authorizing party.' }]}
          >
            <Input id="roe-party" maxLength={300} />
          </Form.Item>
          <Form.Item
            label="Document SHA-256 hash"
            name="documentHash"
            extra="64 hex characters. The signed document remains outside this system."
            rules={[{ required: true, message: 'Enter the document hash.' }]}
          >
            <Input id="roe-hash" maxLength={64} autoComplete="off" />
          </Form.Item>
          <Form.Item
            label="Signature metadata"
            name="signatureMetadata"
            rules={[{ required: true, message: 'Enter the signature metadata.' }]}
          >
            <Input id="roe-signature" maxLength={2000} />
          </Form.Item>
          <Form.Item
            label="Valid from (UTC)"
            name="validFrom"
            rules={[{ required: true, message: 'Enter the validity start.' }]}
          >
            <Input id="roe-from" type="datetime-local" />
          </Form.Item>
          <Form.Item
            label="Valid until (UTC)"
            name="validUntil"
            rules={[{ required: true, message: 'Enter the validity end.' }]}
          >
            <Input id="roe-until" type="datetime-local" />
          </Form.Item>
          <Form.Item label="Time zone" name="timeZoneId">
            <Input id="roe-timezone" maxLength={100} />
          </Form.Item>
          <Form.Item label="Allow rules (comma separated)" name="allowRules">
            <Input id="roe-allow" placeholder="app.lab.example, *.lab.example" />
          </Form.Item>
          <Form.Item label="Deny rules (comma separated)" name="denyRules">
            <Input id="roe-deny" placeholder="admin.lab.example" />
          </Form.Item>
          <Form.Item label="Permitted action classes" name="permittedActionClasses">
            <Checkbox.Group
              options={ACTION_CLASSES.map((actionClass) => ({
                label: actionClass,
                value: actionClass
              }))}
            />
          </Form.Item>
          <Form.Item label="Rate limit name" name="rateName">
            <Input id="roe-rate-name" maxLength={100} />
          </Form.Item>
          <Form.Item label="Max actions" name="rateMaxActions">
            <InputNumber id="roe-rate-max" min={1} style={{ width: '100%' }} />
          </Form.Item>
          <Form.Item label="Window (seconds)" name="rateWindowSeconds">
            <InputNumber id="roe-rate-window" min={1} style={{ width: '100%' }} />
          </Form.Item>
          <Button type="primary" htmlType="submit" loading={submitting} disabled={busy}>
            Create RoE draft
          </Button>
        </Form>
      </Card>
    </Space>
  );
}
