import { useCallback, useEffect, useMemo, useState } from 'react';

import {
  Alert,
  Button,
  Card,
  Descriptions,
  Drawer,
  Progress,
  Space,
  Table,
  Tag,
  Typography
} from 'antd';
import type { ColumnsType } from 'antd/es/table';

import { getCoverage, getGraph } from '../../../api/governance';
import type {
  CoverageReport,
  GraphAsset,
  GraphView
} from '../../../api/types';
import GraphCanvas from '../../graph/GraphCanvas';
import PageSkeleton from '../../common/PageSkeleton';
import StatusBadge from '../../common/StatusBadge';
import { computeForceLayout } from '../../../lib/graphLayout';
import { formatUtc } from '../../../lib/format';

const { Text, Title } = Typography;

const MAX_VISIBLE_ASSETS = 300;
const MAX_VISIBLE_EDGES = 600;

function truncate(value: string, length: number): string {
  return value.length <= length ? value : `${value.slice(0, length)}…`;
}

function coverageNodeClass(coverage: string): string {
  switch (coverage) {
    case 'Explored':
      return 'asset-tested';
    case 'Denied':
      return 'asset-denied';
    case 'Unknown':
      return 'asset-unknown';
    default:
      return 'asset-untested';
  }
}

interface CoverageSummary {
  total: number;
  tested: number;
  untested: number;
  denied: number;
  unknown: number;
}

function summarize(coverage: CoverageReport): CoverageSummary {
  return {
    total: coverage.assets.length,
    tested: coverage.assets.filter((item) => item.status === 'Explored').length,
    untested: coverage.assets.filter(
      (item) => item.status === 'Unexplored' || item.status === 'InProgress'
    ).length,
    denied: coverage.assets.filter((item) => item.status === 'Denied').length,
    unknown: coverage.assets.filter((item) => item.status === 'Unknown').length
  };
}

export default function AssetCoverageTab({
  engagementId
}: {
  engagementId: string;
}) {
  const [graph, setGraph] = useState<GraphView | null>(null);
  const [coverage, setCoverage] = useState<CoverageReport | null>(null);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState<string | null>(null);
  const [viewMode, setViewMode] = useState<'graph' | 'table'>('graph');
  const [selectedAsset, setSelectedAsset] = useState<GraphAsset | null>(null);

  const load = useCallback(
    async (signal?: AbortSignal) => {
      setLoading(true);
      setError(null);
      try {
        const [loadedGraph, loadedCoverage] = await Promise.all([
          getGraph(engagementId, signal),
          getCoverage(engagementId, signal)
        ]);
        if (!signal?.aborted) {
          setGraph(loadedGraph);
          setCoverage(loadedCoverage);
        }
      } catch (caught) {
        if (!signal?.aborted) {
          setError(
            caught instanceof Error ? caught.message : 'Asset coverage could not be loaded.'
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

  const summary = useMemo(
    () => (coverage ? summarize(coverage) : null),
    [coverage]
  );

  const coverageFor = useCallback(
    (assetId: string): string =>
      coverage?.assets.find((item) => item.id === assetId)?.status ?? 'Unknown',
    [coverage]
  );

  const visibleAssets = useMemo(
    () => (graph ? graph.assets.slice(0, MAX_VISIBLE_ASSETS) : []),
    [graph]
  );
  const visibleEdges = useMemo(() => {
    if (!graph) {
      return [];
    }

    const ids = new Set(visibleAssets.map((asset) => asset.id));
    return graph.assetEdges
      .filter((edge) => ids.has(edge.fromAssetId) && ids.has(edge.toAssetId))
      .slice(0, MAX_VISIBLE_EDGES);
  }, [graph, visibleAssets]);

  const positions = useMemo(
    () =>
      computeForceLayout(
        visibleAssets.map((asset) => asset.id),
        visibleEdges.map((edge) => ({ from: edge.fromAssetId, to: edge.toAssetId }))
      ),
    [visibleAssets, visibleEdges]
  );

  const width = Math.max(
    620,
    ...[...positions.values()].map((position) => position.x + 220),
    620
  );
  const height = Math.max(
    520,
    ...[...positions.values()].map((position) => position.y + 180),
    520
  );

  const assetLabel = useCallback(
    (id: string): string =>
      graph?.assets.find((asset) => asset.id === id)?.value ?? id,
    [graph]
  );

  const linkedNodes = useMemo(() => {
    if (!selectedAsset || !graph) {
      return [];
    }

    const nodeIds = new Set(
      graph.anchors
        .filter((anchor) => anchor.assetId === selectedAsset.id)
        .map((anchor) => anchor.nodeId)
    );
    return graph.nodes.filter((node) => nodeIds.has(node.id));
  }, [graph, selectedAsset]);

  const testedPercent =
    summary && summary.total > 0
      ? Math.round((summary.tested * 1000) / summary.total) / 10
      : 0;

  const tableColumns: ColumnsType<GraphAsset> = [
    { title: 'Type', dataIndex: 'type', key: 'type' },
    { title: 'Value', dataIndex: 'value', key: 'value' },
    {
      title: 'Coverage',
      key: 'coverage',
      render: (_value: unknown, asset) => (
        <StatusBadge status={coverageFor(asset.id)} />
      )
    },
    {
      title: 'Provenance',
      dataIndex: 'provenance',
      key: 'provenance',
      render: (value: string | null) => value ?? '—'
    },
    {
      title: 'Relationships',
      key: 'relationships',
      render: (_value: unknown, asset) => (
        <Space wrap size={4}>
          {graph?.assetEdges
            .filter((edge) => edge.fromAssetId === asset.id)
            .map((edge) => (
              <Tag key={edge.id}>
                {edge.relationship} → {assetLabel(edge.toAssetId)}
              </Tag>
            ))}
        </Space>
      )
    }
  ];

  return (
    <Space orientation="vertical" size="large" style={{ width: '100%' }}>
      <Card aria-label="Asset coverage controls">
        <div
          style={{
            display: 'flex',
            flexWrap: 'wrap',
            alignItems: 'center',
            justifyContent: 'space-between',
            gap: 16
          }}
        >
          <Space wrap>
            <Text strong>Asset coverage</Text>
            {summary ? (
              <>
                <Tag>In scope {summary.total}</Tag>
                <Tag color="success">Tested {summary.tested}</Tag>
                <Tag>Untested {summary.untested}</Tag>
                <Tag color="error">Denied {summary.denied}</Tag>
                <Tag color="warning">Unknown {summary.unknown}</Tag>
              </>
            ) : null}
            <Text type="secondary" style={{ fontSize: 12 }}>
              States: tested · untested · denied · unknown
            </Text>
          </Space>
          <Space wrap>
            <Button
              type={viewMode === 'graph' ? 'primary' : 'default'}
              onClick={() => setViewMode('graph')}
            >
              Graph view
            </Button>
            <Button
              type={viewMode === 'table' ? 'primary' : 'default'}
              onClick={() => setViewMode('table')}
            >
              Accessible table view
            </Button>
            <Button onClick={() => void load()} disabled={loading}>
              Refresh
            </Button>
          </Space>
        </div>
        {summary && summary.total > 0 ? (
          <Progress
            percent={testedPercent}
            format={(percent) => `${percent ?? 0}% tested`}
            style={{ marginTop: 16 }}
          />
        ) : null}
      </Card>

      {coverage && coverage.notes.length > 0 ? (
        <Alert
          type="info"
          showIcon
          role="status"
          title={`Partial/evidence-bound: ${coverage.notes}`}
        />
      ) : null}

      {loading ? (
        <PageSkeleton rows={4} label="Loading asset coverage…" />
      ) : error !== null ? (
        <Alert type="error" showIcon role="alert" title={error} />
      ) : graph === null || graph.assets.length === 0 ? (
        <Alert type="info" showIcon title="No assets recorded yet." />
      ) : viewMode === 'table' ? (
        <Card title="Assets and coverage (accessible view)">
          <Table<GraphAsset>
            rowKey="id"
            aria-label="Assets and coverage (accessible view)"
            size="small"
            pagination={false}
            columns={tableColumns}
            dataSource={graph.assets}
          />
        </Card>
      ) : (
        <>
          {graph.assets.length > visibleAssets.length ? (
            <Alert
              type="info"
              showIcon
              role="status"
              title={`Showing ${visibleAssets.length} of ${graph.assets.length} assets. Narrow the snapshot or use the accessible table for the rest.`}
            />
          ) : null}
          <Card>
            <GraphCanvas
              width={width}
              height={height}
              ariaLabel={`Asset coverage graph with ${graph.assets.length} assets`}
              minimapDots={visibleAssets.flatMap((asset) => {
                const position = positions.get(asset.id);
                return position ? [{ cx: position.x + 42, cy: position.y + 27 }] : [];
              })}
            >
              {visibleEdges.map((edge) => {
                const from = positions.get(edge.fromAssetId);
                const to = positions.get(edge.toAssetId);
                return from && to ? (
                  <path
                    key={edge.id}
                    className="graph-edge"
                    d={`M ${from.x + 84} ${from.y + 22} L ${to.x} ${to.y + 22}`}
                  />
                ) : null;
              })}
              {visibleAssets.map((asset) => {
                const position = positions.get(asset.id);
                if (!position) {
                  return null;
                }

                const coverageStatus = coverageFor(asset.id);
                const selected = selectedAsset?.id === asset.id;
                return (
                  <g
                    key={asset.id}
                    className={`graph-node${selected ? ' selected' : ''}`}
                    transform={`translate(${position.x},${position.y})`}
                    tabIndex={0}
                    role="button"
                    aria-label={`${asset.type}: ${asset.value}, ${coverageStatus}`}
                    onClick={() => setSelectedAsset(asset)}
                    onKeyDown={(event) => {
                      if (event.key === 'Enter' || event.key === ' ') {
                        event.preventDefault();
                        setSelectedAsset(asset);
                      }
                    }}
                  >
                    <circle
                      cx={42}
                      cy={27}
                      r={27}
                      className={coverageNodeClass(coverageStatus)}
                    />
                    <text
                      x={42}
                      y={31}
                      textAnchor="middle"
                      className="graph-node-label"
                    >
                      {asset.type.slice(0, 1)}
                    </text>
                    <text x={78} y={24} className="graph-node-label">
                      {truncate(asset.value, 22)}
                    </text>
                    <text x={78} y={40} className="graph-node-type">
                      {coverageStatus}
                    </text>
                  </g>
                );
              })}
            </GraphCanvas>
          </Card>
        </>
      )}

      <Drawer
        title={selectedAsset?.value ?? 'Asset'}
        open={selectedAsset !== null}
        onClose={() => setSelectedAsset(null)}
        size={440}
        destroyOnHidden
      >
        {selectedAsset ? (
          <Space orientation="vertical" size="middle" style={{ width: '100%' }}>
            <Descriptions column={1} size="small">
              <Descriptions.Item label="Type">{selectedAsset.type}</Descriptions.Item>
              <Descriptions.Item label="Coverage">
                <StatusBadge status={coverageFor(selectedAsset.id)} />
              </Descriptions.Item>
              <Descriptions.Item label="Discovered">
                {formatUtc(selectedAsset.discoveredAtUtc)}
              </Descriptions.Item>
            </Descriptions>
            <div>
              <Title level={5}>Provenance</Title>
              <Text>{selectedAsset.provenance ?? 'No provenance recorded.'}</Text>
            </div>
            <div>
              <Title level={5}>Linked exploration nodes</Title>
              {linkedNodes.length === 0 ? (
                <Text type="secondary">No linked nodes.</Text>
              ) : (
                <ul style={{ margin: 0, paddingLeft: 18 }}>
                  {linkedNodes.map((node) => (
                    <li key={node.id}>
                      <Tag>{node.type}</Tag> <Text>{node.label}</Text>
                    </li>
                  ))}
                </ul>
              )}
            </div>
          </Space>
        ) : null}
      </Drawer>
    </Space>
  );
}
