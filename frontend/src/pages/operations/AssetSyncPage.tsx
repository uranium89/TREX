import { useCallback, useEffect, useState } from 'react';

import {
  Alert,
  App,
  Button,
  Card,
  Input,
  Select,
  Space,
  Table,
  Tabs,
  Tag,
  Typography
} from 'antd';
import {
  getAssetSyncHistory,
  importAssetSync,
  previewAssetSync,
  stageAssetSync
} from '../../api/operations';
import { listEngagementWorkspace } from '../../api/governance';
import type {
  AssetSyncHistoryItem,
  AssetSyncItem,
  AssetSyncPreviewResult
} from '../../api/types';
import StatusBadge from '../../components/common/StatusBadge';
import { formatUtc } from '../../lib/format';

const { Title, Text, Paragraph } = Typography;

const DEFAULT_PAYLOAD =
  '[\n  {"type":"host","value":"app.lab.example"},\n  {"type":"ip","value":"203.0.113.10"}\n]';

interface EngagementOption {
  id: string;
  name: string;
}

export default function AssetSyncPage() {
  const { message } = App.useApp();
  const [source, setSource] = useState<'file' | 'connector'>('file');
  const [payload, setPayload] = useState(DEFAULT_PAYLOAD);
  const [connectorUrl, setConnectorUrl] = useState('');
  const [preview, setPreview] = useState<AssetSyncPreviewResult | null>(null);
  const [history, setHistory] = useState<AssetSyncHistoryItem[]>([]);
  const [engagements, setEngagements] = useState<EngagementOption[]>([]);
  const [stageEngagementId, setStageEngagementId] = useState<string | undefined>(
    undefined
  );
  const [authorizingParty, setAuthorizingParty] = useState('Asset sync staging');
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [statusMessage, setStatusMessage] = useState<string | null>(null);

  const previewRequest = useCallback(() => {
    return source === 'file'
      ? { payload, format: 'auto' as const }
      : { connectorUrl };
  }, [connectorUrl, payload, source]);

  const loadHistory = useCallback(async (signal?: AbortSignal) => {
    try {
      const result = await getAssetSyncHistory(signal);
      if (!signal?.aborted) {
        setHistory(result);
      }
    } catch {
      // History is supplementary; preview/import failures surface separately.
    }
  }, []);

  useEffect(() => {
    const controller = new AbortController();
    void loadHistory(controller.signal);
    return () => controller.abort();
  }, [loadHistory]);

  useEffect(() => {
    let cancelled = false;
    void (async () => {
      try {
        const result = await listEngagementWorkspace({ page: 1, pageSize: 100 });
        if (!cancelled) {
          setEngagements(
            result.items.map((item) => ({ id: item.id, name: item.name }))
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

  async function handlePreview(): Promise<void> {
    setBusy(true);
    setError(null);
    try {
      const result = await previewAssetSync(previewRequest());
      setPreview(result);
      setStatusMessage('Preview ready.');
    } catch (caught) {
      setError(
        caught instanceof Error ? caught.message : 'The preview could not be built.'
      );
    } finally {
      setBusy(false);
    }
  }

  async function handleImport(): Promise<void> {
    if (preview === null) {
      return;
    }

    setBusy(true);
    setError(null);
    try {
      const newItems = preview.items.filter((item) => item.isNew);
      const imported = await importAssetSync(newItems);
      const text = `Imported ${imported.newAssetsCount} assets; ${imported.duplicateSkippedCount} skipped.`;
      setStatusMessage(text);
      message.success(text);
      setPreview(await previewAssetSync(previewRequest()));
      await loadHistory();
    } catch (caught) {
      setError(
        caught instanceof Error ? caught.message : 'The import failed.'
      );
    } finally {
      setBusy(false);
    }
  }

  async function handleStage(): Promise<void> {
    if (preview === null || !stageEngagementId) {
      setError('Select an engagement.');
      return;
    }

    setBusy(true);
    setError(null);
    try {
      const newItems = preview.items.filter((item) => item.isNew);
      const result = await stageAssetSync({
        engagementId: stageEngagementId,
        items: newItems,
        authorizingParty
      });
      const text = `Draft RoE v${result.roeVersion} created with ${result.ruleCount} rules. It still requires independent approval.`;
      setStatusMessage(text);
      message.success(text);
      await loadHistory();
    } catch (caught) {
      setError(
        caught instanceof Error ? caught.message : 'Draft RoE staging failed.'
      );
    } finally {
      setBusy(false);
    }
  }

  return (
    <main>
      <Space orientation="vertical" size="large" style={{ width: '100%' }}>
        <div>
          <Title level={2} style={{ margin: 0 }}>
            Asset Sync
          </Title>
          <Paragraph type="secondary" style={{ marginBottom: 0 }}>
            Import external ASM inventory. Importing never authorizes scanning;
            staging creates a Draft RoE only and still needs separate human
            approval.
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

        <Tabs
          activeKey={source}
          onChange={(key) => setSource(key === 'connector' ? 'connector' : 'file')}
          items={[
            {
              key: 'file',
              label: 'JSON / CSV import',
              children: (
                <Card>
                  <Space orientation="vertical" size="middle" style={{ width: '100%' }}>
                    <div>
                      <label htmlFor="sync-payload">
                        Payload (JSON array or CSV <Text code>type,value</Text>)
                      </label>
                      <Input.TextArea
                        id="sync-payload"
                        rows={8}
                        value={payload}
                        onChange={(event) => setPayload(event.target.value)}
                      />
                    </div>
                    <Button
                      type="primary"
                      loading={busy}
                      onClick={() => void handlePreview()}
                    >
                      Preview import
                    </Button>
                  </Space>
                </Card>
              )
            },
            {
              key: 'connector',
              label: 'ScopeSentry API',
              children: (
                <Card>
                  <Space orientation="vertical" size="middle" style={{ width: '100%' }}>
                    <div>
                      <label htmlFor="sync-url">
                        Connector URL (JSON asset export)
                      </label>
                      <Input
                        id="sync-url"
                        placeholder="https://asm.example.com/export"
                        value={connectorUrl}
                        onChange={(event) => setConnectorUrl(event.target.value)}
                      />
                    </div>
                    <Text type="secondary">
                      Loopback, private, and metadata addresses are rejected before
                      any request.
                    </Text>
                    <Button
                      type="primary"
                      loading={busy}
                      onClick={() => void handlePreview()}
                    >
                      Preview import
                    </Button>
                  </Space>
                </Card>
              )
            }
          ]}
        />

        {preview !== null ? (
          <Card
            title="Preview"
            aria-label="Preview"
            extra={
              <Text type="secondary">
                {preview.newAssetsCount} new · {preview.duplicateSkippedCount}{' '}
                already exist
              </Text>
            }
          >
            <Table<AssetSyncItem>
              rowKey={(item) => `${item.kind}-${item.value}`}
              aria-label="Import preview"
              size="small"
              pagination={false}
              dataSource={preview.items}
              columns={[
                {
                  title: 'Kind',
                  dataIndex: 'kind',
                  key: 'kind',
                  render: (value: string) => <Tag>{value}</Tag>
                },
                { title: 'Value', dataIndex: 'value', key: 'value' },
                {
                  title: 'State',
                  dataIndex: 'isNew',
                  key: 'isNew',
                  render: (value: boolean) => (
                    <StatusBadge
                      status={value ? 'Active' : 'Disabled'}
                      label={value ? 'New' : 'Already exists'}
                    />
                  )
                }
              ]}
            />
            <Button
              type="primary"
              loading={busy}
              onClick={() => void handleImport()}
              style={{ marginTop: 16 }}
            >
              Import to Asset Graph
            </Button>
          </Card>
        ) : null}

        {preview !== null && preview.newAssetsCount > 0 ? (
          <Card
            title="Stage selected assets into a Draft RoE"
            aria-label="Stage selected assets into a Draft RoE"
          >
            <Paragraph type="secondary">
              Staging creates a Draft RoE only; it still requires independent human
              approval.
            </Paragraph>
            <Space wrap>
              <div>
                <label htmlFor="stage-engagement">Engagement</label>
                <Select
                  id="stage-engagement"
                  aria-label="Engagement"
                  placeholder="Select engagement"
                  value={stageEngagementId}
                  onChange={setStageEngagementId}
                  options={engagements.map((engagement) => ({
                    value: engagement.id,
                    label: engagement.name
                  }))}
                  style={{ width: 260, display: 'block' }}
                />
              </div>
              <div>
                <label htmlFor="stage-party">Authorizing party</label>
                <Input
                  id="stage-party"
                  value={authorizingParty}
                  onChange={(event) => setAuthorizingParty(event.target.value)}
                  maxLength={300}
                  style={{ width: 280, display: 'block' }}
                />
              </div>
            </Space>
            <Button
              loading={busy}
              onClick={() => void handleStage()}
              style={{ marginTop: 16 }}
            >
              Create Draft RoE
            </Button>
          </Card>
        ) : null}

        <Card title="Sync history" aria-label="Sync history">
          {history.length === 0 ? (
            <Text type="secondary">No sync activity recorded yet.</Text>
          ) : (
            <Table<AssetSyncHistoryItem>
              rowKey="sequence"
              aria-label="Sync history"
              size="small"
              pagination={false}
              dataSource={history}
              columns={[
                {
                  title: 'Time (UTC)',
                  dataIndex: 'occurredAtUtc',
                  key: 'occurredAtUtc',
                  render: (value: string) => formatUtc(value)
                },
                { title: 'Actor', dataIndex: 'actorId', key: 'actorId' },
                {
                  title: 'Reason',
                  dataIndex: 'reason',
                  key: 'reason',
                  render: (value: string | null) => value ?? '—'
                }
              ]}
            />
          )}
        </Card>
      </Space>
    </main>
  );
}
