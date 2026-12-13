import { useCallback, useEffect, useState } from 'react';

import { Alert, Button, Card, Space, Table, Tag, Typography } from 'antd';
import type { ColumnsType } from 'antd/es/table';

import { listTemplates } from '../api/governance';
import type { TemplateListItem } from '../api/types';
import { useAuth } from '../auth/AuthContext';
import PageSkeleton from '../components/common/PageSkeleton';

const { Title, Text } = Typography;

export default function TemplatesPage() {
  const { session } = useAuth();
  const [templates, setTemplates] = useState<TemplateListItem[]>([]);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState<string | null>(null);

  const load = useCallback(async (signal?: AbortSignal) => {
    setLoading(true);
    setError(null);
    try {
      const result = await listTemplates(signal);
      if (!signal?.aborted) {
        setTemplates(result);
      }
    } catch (caught) {
      if (!signal?.aborted) {
        setError(
          caught instanceof Error ? caught.message : 'Templates could not be loaded.'
        );
      }
    } finally {
      if (!signal?.aborted) {
        setLoading(false);
      }
    }
  }, []);

  useEffect(() => {
    const controller = new AbortController();
    void load(controller.signal);
    return () => controller.abort();
  }, [load]);

  const columns: ColumnsType<TemplateListItem> = [
    { title: 'Name', dataIndex: 'name', key: 'name' },
    {
      title: 'Version',
      dataIndex: 'version',
      key: 'version',
      render: (value: number) => <Tag>v{value}</Tag>
    },
    {
      title: 'Budget',
      key: 'budget',
      render: (_value: unknown, template) =>
        template.budgetMaxActions === null ? (
          <Text type="secondary">Not set</Text>
        ) : (
          `${template.budgetMaxActions} actions / ${template.budgetMaxTokens ?? '—'} tokens / ${template.budgetMaxDurationSeconds ?? '—'} s`
        )
    },
    {
      title: 'Rate limits',
      dataIndex: 'rateLimits',
      key: 'rateLimits',
      render: (value: TemplateListItem['rateLimits']) =>
        value.length === 0 ? (
          <Text type="secondary">None</Text>
        ) : (
          <Space wrap size={4}>
            {value.map((limit) => (
              <Tag key={limit.name}>
                {limit.name}: {limit.maxActions} / {limit.window}
              </Tag>
            ))}
          </Space>
        )
    },
    {
      title: 'Tool profiles',
      dataIndex: 'toolProfiles',
      key: 'toolProfiles',
      render: (value: string[]) =>
        value.length === 0 ? (
          <Text type="secondary">None</Text>
        ) : (
          <Space wrap size={4}>
            {value.map((profile) => (
              <Tag key={profile}>{profile}</Tag>
            ))}
          </Space>
        )
    }
  ];

  return (
    <main>
      <Space orientation="vertical" size="large" style={{ width: '100%' }}>
        <div>
          <Title level={2} style={{ margin: 0 }}>
            Engagement templates
          </Title>
          <Typography.Paragraph type="secondary">
            Templates store configuration only. Starting from one creates a Draft
            engagement that still needs a newly authored and approved Rules of
            Engagement.
          </Typography.Paragraph>
        </div>

        <Alert
          type="info"
          showIcon
          title="Read-only non-authorizing configuration"
          description="Templates never grant scope, credentials, or approval authority. Every engagement created from a template starts in Draft."
        />

        {loading ? (
          <PageSkeleton rows={4} label="Loading templates…" />
        ) : error !== null ? (
          <Alert
            type="error"
            showIcon
            role="alert"
            title="Could not load templates"
            description={error}
            action={
              <Button size="small" onClick={() => void load()}>
                Retry
              </Button>
            }
          />
        ) : templates.length === 0 ? (
          <Alert
            type="info"
            showIcon
            title="No templates are configured for this tenant."
          />
        ) : (
          <Card
            title="Non-authorizing templates"
            aria-label="Non-authorizing templates"
          >
            <Typography.Paragraph type="secondary">
              {templates.length} template(s) available in tenant{' '}
              {session?.tenantId ?? ''}
            </Typography.Paragraph>
            <Table<TemplateListItem>
              rowKey="id"
              aria-label="Non-authorizing templates"
              columns={columns}
              dataSource={templates}
              pagination={false}
            />
          </Card>
        )}
      </Space>
    </main>
  );
}
