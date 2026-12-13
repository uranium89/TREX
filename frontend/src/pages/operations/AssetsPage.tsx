import { useCallback, useEffect, useState } from 'react';

import {
  Alert,
  Button,
  Card,
  Space,
  Table,
  Tabs,
  Tag,
  Typography
} from 'antd';
import type { ColumnsType } from 'antd/es/table';
import { Link } from 'react-router-dom';

import { searchAssets } from '../../api/operations';
import type { AssetSearchPage, GlobalAssetItem } from '../../api/types';
import PageSkeleton from '../../components/common/PageSkeleton';
import { formatUtc, shortId } from '../../lib/format';

const { Title, Text, Paragraph } = Typography;

function renderNode(
  asset: GlobalAssetItem,
  items: GlobalAssetItem[],
  depth: number,
  keyPrefix: string
): React.ReactNode {
  const children = items
    .filter((item) => item.parentAssetId === asset.id)
    .sort((a, b) => a.value.localeCompare(b.value));

  return (
    <li key={`${keyPrefix}-${asset.id}`} style={{ paddingLeft: depth * 18 }}>
      <Tag>{asset.type}</Tag> <Text strong>{asset.value}</Text>{' '}
      <Text type="secondary">
        ·{' '}
        {asset.engagementName.trim().length > 0
          ? asset.engagementName
          : shortId(asset.engagementId)}
      </Text>
      {children.length > 0 ? (
        <ul style={{ listStyle: 'none', margin: '4px 0', padding: 0 }}>
          {children.map((child, index) =>
            renderNode(child, items, depth + 1, `${keyPrefix}-${index}`)
          )}
        </ul>
      ) : null}
    </li>
  );
}

export default function AssetsPage() {
  const [result, setResult] = useState<AssetSearchPage | null>(null);
  const [searchText, setSearchText] = useState('');
  const [viewMode, setViewMode] = useState<'hierarchy' | 'table'>('hierarchy');
  const [page, setPage] = useState(1);
  const [pageSize, setPageSize] = useState(50);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState<string | null>(null);

  const load = useCallback(
    async (signal?: AbortSignal) => {
      setLoading(true);
      setError(null);
      try {
        const loaded = await searchAssets(searchText || undefined, page, pageSize, signal);
        if (!signal?.aborted) {
          setResult(loaded);
        }
      } catch (caught) {
        if (!signal?.aborted) {
          setError(
            caught instanceof Error ? caught.message : 'Assets could not be loaded.'
          );
        }
      } finally {
        if (!signal?.aborted) {
          setLoading(false);
        }
      }
    },
    [page, pageSize, searchText]
  );

  useEffect(() => {
    const controller = new AbortController();
    void load(controller.signal);
    return () => controller.abort();
  }, [load]);

  const items = result?.items ?? [];
  const total = result?.total ?? 0;

  const ids = new Set(items.map((item) => item.id));
  const roots = items
    .filter((item) => item.parentAssetId === null || !ids.has(item.parentAssetId))
    .sort((a, b) => a.type.localeCompare(b.type) || a.value.localeCompare(b.value));

  const columns: ColumnsType<GlobalAssetItem> = [
    {
      title: 'Type',
      dataIndex: 'type',
      key: 'type',
      render: (value: string) => <Tag>{value}</Tag>
    },
    { title: 'Value', dataIndex: 'value', key: 'value' },
    {
      title: 'Engagement',
      key: 'engagement',
      render: (_value: unknown, asset) => (
        <Link to={`/engagements/${asset.engagementId}?tab=test-assets`}>
          {asset.engagementName.trim().length > 0
            ? asset.engagementName
            : shortId(asset.engagementId)}
        </Link>
      )
    },
    { title: 'Source', dataIndex: 'source', key: 'source' },
    { title: 'Edges', dataIndex: 'edgeCount', key: 'edgeCount' },
    {
      title: 'Discovered (UTC)',
      dataIndex: 'discoveredAtUtc',
      key: 'discoveredAtUtc',
      render: (value: string) => formatUtc(value)
    }
  ];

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
          <div>
            <Title level={2} style={{ margin: 0 }}>
              Assets
            </Title>
            <Paragraph type="secondary" style={{ marginBottom: 0 }}>
              Global tenant inventory. Structured filters: <Text code>type:host</Text>,{' '}
              <Text code>value:*.example.com</Text>,{' '}
              <Text code>engagement:name</Text>, <Text code>source:proxy</Text>, or
              free text.
            </Paragraph>
          </div>
          <Button onClick={() => void load()} disabled={loading}>
            Refresh
          </Button>
        </div>

        <Card title="Asset filters" aria-label="Asset filters">
          <Space wrap>
            <div>
              <label htmlFor="asset-search">Structured search</label>
              <input
                id="asset-search"
                placeholder="type:host value:*.lab.example"
                value={searchText}
                onChange={(event) => {
                  setSearchText(event.target.value);
                  setPage(1);
                }}
                onKeyDown={(event) => {
                  if (event.key === 'Enter') {
                    void load();
                  }
                }}
                style={{ width: 320, display: 'block' }}
              />
            </div>
            <Text type="secondary">{total} assets</Text>
            <Text type="secondary">
              Parsed filter: {result?.parsedFilter ?? 'none'}
            </Text>
          </Space>
        </Card>

        {loading && items.length === 0 ? (
          <PageSkeleton rows={6} label="Loading assets…" />
        ) : error !== null ? (
          <Alert type="error" showIcon role="alert" title={error} />
        ) : items.length === 0 ? (
          <Alert
            type="info"
            showIcon
            title="No assets match this tenant and filter."
          />
        ) : (
          <Tabs
            activeKey={viewMode}
            onChange={(key) =>
              setViewMode(key === 'table' ? 'table' : 'hierarchy')
            }
            items={[
              {
                key: 'hierarchy',
                label: 'Hierarchy',
                children: (
                  <Card>
                    <Paragraph type="secondary">
                      Companies / roots appear first when a Contains relationship
                      exists; otherwise assets render flat.
                    </Paragraph>
                    <ul style={{ listStyle: 'none', margin: 0, padding: 0 }}>
                      {roots.map((root, index) =>
                        renderNode(root, items, 0, `root-${index}`)
                      )}
                    </ul>
                  </Card>
                )
              },
              {
                key: 'table',
                label: 'Table',
                children: (
                  <Card>
                    <Table<GlobalAssetItem>
                      rowKey="id"
                      aria-label="Assets"
                      columns={columns}
                      dataSource={items}
                      loading={loading}
                      pagination={{
                        current: page,
                        pageSize,
                        total,
                        showSizeChanger: true,
                        pageSizeOptions: [50, 100],
                        onChange: (nextPage, nextPageSize) => {
                          setPage(nextPage);
                          setPageSize(nextPageSize);
                        }
                      }}
                    />
                  </Card>
                )
              }
            ]}
          />
        )}
      </Space>
    </main>
  );
}
