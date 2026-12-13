import { useCallback, useEffect, useState } from 'react';

import {
  Alert,
  Button,
  Card,
  Col,
  Input,
  Row,
  Select,
  Space,
  Table,
  Tag,
  Typography
} from 'antd';
import { FolderOpenOutlined, FileTextOutlined } from '@ant-design/icons';

import { listEngagementWorkspace } from '../../api/governance';
import {
  listWorkspaceFiles,
  previewWorkspaceFile
} from '../../api/operations';
import type {
  EngagementListItem,
  WorkspaceEntry,
  WorkspacePreview
} from '../../api/types';
import { formatUtc } from '../../lib/format';

const { Title, Text, Paragraph } = Typography;

const ALL_VALUE = '__all__';

export default function WorkspacePage() {
  const [engagements, setEngagements] = useState<EngagementListItem[]>([]);
  const [entries, setEntries] = useState<WorkspaceEntry[]>([]);
  const [preview, setPreview] = useState<WorkspacePreview | null>(null);
  const [selectedEngagement, setSelectedEngagement] = useState(ALL_VALUE);
  const [currentPath, setCurrentPath] = useState<string | null>(null);
  const [pathText, setPathText] = useState('');
  const [error, setError] = useState<string | null>(null);
  const [loading, setLoading] = useState(false);

  useEffect(() => {
    let cancelled = false;
    void (async () => {
      try {
        const result = await listEngagementWorkspace({ page: 1, pageSize: 100 });
        if (!cancelled) {
          setEngagements(
            result.items.map((item) => ({
              id: item.id,
              name: item.name,
              state: item.state,
              createdAtUtc: item.createdAtUtc,
              updatedAtUtc: item.updatedAtUtc,
              templateId: null,
              templateVersion: null
            }))
          );
        }
      } catch (caught) {
        if (!cancelled) {
          setError(
            caught instanceof Error
              ? caught.message
              : 'Engagements could not be loaded.'
          );
        }
      }
    })();
    return () => {
      cancelled = true;
    };
  }, []);

  const browse = useCallback(
    async (engagementId: string, path: string | null) => {
      setError(null);
      setPreview(null);
      setCurrentPath(path);
      setPathText(path ?? '');
      if (engagementId === ALL_VALUE) {
        setEntries([]);
        return;
      }

      setLoading(true);
      try {
        setEntries(await listWorkspaceFiles(engagementId, path ?? undefined));
      } catch (caught) {
        setEntries([]);
        setError(
          caught instanceof Error ? caught.message : 'The directory could not be listed.'
        );
      } finally {
        setLoading(false);
      }
    },
    []
  );

  async function handlePreview(path: string): Promise<void> {
    if (selectedEngagement === ALL_VALUE) {
      return;
    }

    setError(null);
    try {
      setPreview(await previewWorkspaceFile(selectedEngagement, path));
    } catch (caught) {
      setPreview(null);
      setError(
        caught instanceof Error ? caught.message : 'The file could not be previewed.'
      );
    }
  }

  const pathSegments =
    currentPath === null
      ? []
      : currentPath.split('/').filter((segment) => segment.length > 0);

  return (
    <main>
      <Space orientation="vertical" size="large" style={{ width: '100%' }}>
        <div>
          <Title level={2} style={{ margin: 0 }}>
            Workspace
          </Title>
          <Paragraph type="secondary" style={{ marginBottom: 0 }}>
            Read-only, redacted artifact browser. Paths are confined to the
            selected engagement and binary files are never rendered.
          </Paragraph>
        </div>

        <Card title="Workspace filter" aria-label="Workspace filter">
          <Space wrap>
            <div>
              <label htmlFor="workspace-engagement">Engagement</label>
              <Select
                id="workspace-engagement"
                aria-label="Engagement"
                value={selectedEngagement}
                onChange={(value) => {
                  setSelectedEngagement(value);
                  void browse(value, null);
                }}
                options={[
                  { value: ALL_VALUE, label: 'Select an engagement' },
                  ...engagements.map((engagement) => ({
                    value: engagement.id,
                    label: engagement.name
                  }))
                ]}
                style={{ width: 260, display: 'block' }}
              />
            </div>
            <div>
              <label htmlFor="workspace-path">Path</label>
              <Input
                id="workspace-path"
                placeholder="(root)"
                value={pathText}
                onChange={(event) => setPathText(event.target.value)}
                onPressEnter={() =>
                  void browse(
                    selectedEngagement,
                    pathText.trim().length > 0 ? pathText.trim() : null
                  )
                }
                style={{ width: 260, display: 'block' }}
              />
            </div>
            <div>
              <Text type="secondary">
                Preview:{' '}
                {preview === null ? 'none' : preview.relativePath}
              </Text>
            </div>
          </Space>
          {pathSegments.length > 0 ? (
            <Space wrap style={{ marginTop: 12 }} aria-label="Path breadcrumb">
              <Button
                size="small"
                type="link"
                onClick={() => void browse(selectedEngagement, null)}
              >
                (root)
              </Button>
              {pathSegments.map((segment, index) => {
                const target = pathSegments.slice(0, index + 1).join('/');
                return (
                  <span key={target}>
                    {' / '}
                    <Button
                      size="small"
                      type="link"
                      onClick={() => void browse(selectedEngagement, target)}
                    >
                      {segment}
                    </Button>
                  </span>
                );
              })}
            </Space>
          ) : null}
        </Card>

        {error !== null ? (
          <Alert type="error" showIcon role="alert" title={error} />
        ) : null}

        <Row gutter={[24, 24]}>
          <Col xs={24} lg={12}>
            <Card title="Files" aria-label="Files">
              {entries.length === 0 ? (
                <Text type="secondary">
                  {loading ? 'Loading…' : 'No files in this directory.'}
                </Text>
              ) : (
                <Table<WorkspaceEntry>
                  rowKey="relativePath"
                  aria-label="Workspace files"
                  size="small"
                  pagination={false}
                  loading={loading}
                  dataSource={entries}
                  columns={[
                    {
                      title: 'Name',
                      dataIndex: 'name',
                      key: 'name',
                      render: (_value: string, entry) =>
                        entry.isDirectory ? (
                          <Button
                            type="link"
                            size="small"
                            icon={<FolderOpenOutlined />}
                            onClick={() =>
                              void browse(selectedEngagement, entry.relativePath)
                            }
                          >
                            {entry.name}
                          </Button>
                        ) : (
                          <Button
                            type="link"
                            size="small"
                            icon={<FileTextOutlined />}
                            onClick={() => void handlePreview(entry.relativePath)}
                          >
                            {entry.name}{' '}
                            <Text type="secondary">({entry.sizeBytes} B)</Text>
                          </Button>
                        )
                    },
                    {
                      title: 'Size (B)',
                      dataIndex: 'sizeBytes',
                      key: 'sizeBytes'
                    },
                    {
                      title: 'Modified (UTC)',
                      dataIndex: 'modifiedAtUtc',
                      key: 'modifiedAtUtc',
                      render: (value: string) => formatUtc(value)
                    }
                  ]}
                />
              )}
            </Card>
          </Col>

          <Col xs={24} lg={12}>
            <Card
              title="Preview"
              aria-label="Preview"
              extra={
                preview ? (
                  <Space wrap size={4}>
                    <Text type="secondary" style={{ fontSize: 12 }}>
                      {preview.relativePath} · {preview.sizeBytes} B
                    </Text>
                    {preview.truncated ? <Tag color="warning">truncated</Tag> : null}
                    {preview.redacted ? <Tag>redacted</Tag> : null}
                  </Space>
                ) : null
              }
            >
              {preview === null ? (
                <Text type="secondary">Select a text file to preview it.</Text>
              ) : (
                <pre
                  style={{
                    whiteSpace: 'pre-wrap',
                    margin: 0,
                    maxHeight: 480,
                    overflow: 'auto'
                  }}
                >
                  {preview.content}
                </pre>
              )}
            </Card>
          </Col>
        </Row>
      </Space>
    </main>
  );
}
