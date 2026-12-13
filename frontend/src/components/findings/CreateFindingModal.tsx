import { useEffect, useState } from 'react';

import { Alert, Button, Form, Input, Modal, Select, Space } from 'antd';

import { createFinding } from '../../api/findings';
import type {
  CreateFindingRequest,
  FindingSourceKind
} from '../../api/types';

const SOURCE_KINDS: FindingSourceKind[] = [
  'AgentProposal',
  'ToolObservation',
  'Human'
];

interface EngagementOption {
  id: string;
  name: string;
}

interface CreateFindingFormValues {
  engagementId?: string;
  title: string;
  summary: string;
  cvssV4Vector: string;
  cvssScore: number;
  cweId?: string;
  affectedHost: string;
  affectedPort: number;
  sourceKind: FindingSourceKind;
  sourceReference: string;
}

interface CreateFindingModalProps {
  open: boolean;
  /** Fixed engagement (tab context); omit to show the engagement select. */
  lockedEngagementId?: string;
  engagements?: EngagementOption[];
  onClose(): void;
  onCreated(): void | Promise<void>;
}

/** Create-finding dialog shared by the engagement tab and the analyst workspace. */
export default function CreateFindingModal({
  open,
  lockedEngagementId,
  engagements = [],
  onClose,
  onCreated
}: CreateFindingModalProps) {
  const [form] = Form.useForm<CreateFindingFormValues>();
  const [error, setError] = useState<string | null>(null);

  useEffect(() => {
    if (open && lockedEngagementId) {
      form.setFieldsValue({ engagementId: lockedEngagementId });
    }
  }, [open, lockedEngagementId, form]);

  async function handleSubmit(values: CreateFindingFormValues): Promise<void> {
    const engagementId = lockedEngagementId ?? values.engagementId;
    if (!engagementId) {
      return;
    }

    const request: CreateFindingRequest = {
      title: values.title,
      summary: values.summary,
      cvssV4Vector: values.cvssV4Vector,
      cvssScore: values.cvssScore,
      cweId: values.cweId?.trim() ? values.cweId.trim() : null,
      affectedHost: values.affectedHost,
      affectedPort: values.affectedPort,
      sourceKind: values.sourceKind,
      sourceReference: values.sourceReference
    };
    setError(null);
    try {
      await createFinding(engagementId, request);
    } catch (caught) {
      setError(
        caught instanceof Error ? caught.message : 'The finding could not be created.'
      );
      return;
    }

    form.resetFields();
    onClose();
    await onCreated();
  }

  return (
    <Modal
      title="Create finding"
      open={open}
      onCancel={onClose}
      footer={null}
      destroyOnHidden
      width={640}
    >
      {error !== null ? (
        <Alert
          type="error"
          showIcon
          role="alert"
          title={error}
          style={{ marginBottom: 16 }}
        />
      ) : null}
      <Form<CreateFindingFormValues>
        form={form}
        layout="vertical"
        onFinish={(values) => void handleSubmit(values)}
        initialValues={{ sourceKind: 'Human', affectedPort: 443, cvssScore: 0 }}
      >
        {lockedEngagementId ? null : (
          <Form.Item
            label="Engagement"
            name="engagementId"
            rules={[{ required: true, message: 'Select an engagement.' }]}
          >
            <Select
              aria-label="Engagement"
              placeholder="Select an engagement"
              options={engagements.map((engagement) => ({
                value: engagement.id,
                label: engagement.name
              }))}
            />
          </Form.Item>
        )}
        <Form.Item
          label="Title"
          name="title"
          rules={[{ required: true, message: 'Enter a title.' }]}
        >
          <Input maxLength={500} />
        </Form.Item>
        <Form.Item
          label="Summary"
          name="summary"
          rules={[{ required: true, message: 'Enter a summary.' }]}
        >
          <Input.TextArea rows={3} maxLength={4000} />
        </Form.Item>
        <Form.Item
          label="CVSS v4 vector"
          name="cvssV4Vector"
          rules={[{ required: true, message: 'Enter the CVSS v4 vector.' }]}
        >
          <Input placeholder="CVSS:4.0/AV:N/AC:L/AT:N/PR:N/UI:N/VC:H/VI:H/VA:H/SC:N/SI:N/SA:N" />
        </Form.Item>
        <Form.Item label="CVSS score" name="cvssScore">
          <Input type="number" min={0} max={10} step={0.1} />
        </Form.Item>
        <Form.Item label="CWE ID (optional)" name="cweId">
          <Input placeholder="CWE-79" />
        </Form.Item>
        <Form.Item
          label="Affected host"
          name="affectedHost"
          rules={[{ required: true, message: 'Enter the affected host.' }]}
        >
          <Input />
        </Form.Item>
        <Form.Item label="Affected port" name="affectedPort">
          <Input type="number" min={1} max={65535} />
        </Form.Item>
        <Form.Item label="Source kind" name="sourceKind">
          <Select
            options={SOURCE_KINDS.map((kind) => ({ value: kind, label: kind }))}
          />
        </Form.Item>
        <Form.Item
          label="Source reference"
          name="sourceReference"
          rules={[{ required: true, message: 'Enter a source reference.' }]}
        >
          <Input />
        </Form.Item>
        <Space>
          <Button onClick={onClose}>Cancel</Button>
          <Button type="primary" htmlType="submit">
            Create finding
          </Button>
        </Space>
      </Form>
    </Modal>
  );
}
