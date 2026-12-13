import { useCallback, useEffect, useMemo, useState } from 'react';

import {
  Alert,
  Button,
  Card,
  Descriptions,
  Drawer,
  Modal,
  Space,
  Table,
  Tag,
  Typography
} from 'antd';
import type { ColumnsType } from 'antd/es/table';

import {
  getGraph,
  getSessions,
  getTrace,
  listIntents,
  listTraces
} from '../../../api/governance';
import type {
  GraphNode,
  GraphView,
  IntentView,
  SessionStreamView,
  TraceDetail,
  TraceItem
} from '../../../api/types';
import GraphCanvas from '../../graph/GraphCanvas';
import PageSkeleton from '../../common/PageSkeleton';
import StatusBadge from '../../common/StatusBadge';
import { computeDagLayout } from '../../../lib/graphLayout';
import { formatUtc } from '../../../lib/format';

const { Text, Title } = Typography;

const MAX_VISIBLE_NODES = 400;
const MAX_VISIBLE_EDGES = 800;

function truncate(value: string, length: number): string {
  return value.length <= length ? value : `${value.slice(0, length)}…`;
}

function edgePath(from: { x: number; y: number }, to: { x: number; y: number }): string {
  return `M ${from.x + 164} ${from.y + 27} C ${from.x + 224} ${from.y + 27}, ${to.x - 60} ${to.y + 27}, ${to.x} ${to.y + 27}`;
}

function nodeClass(type: string): string {
  switch (type) {
    case 'Goal':
      return 'node-goal';
    case 'Intent':
      return 'node-intent';
    case 'Fact':
      return 'node-fact';
    default:
      return 'node-finding';
  }
}

export default function ExplorationGraphTab({
  engagementId
}: {
  engagementId: string;
}) {
  const [graph, setGraph] = useState<GraphView | null>(null);
  const [intents, setIntents] = useState<IntentView[]>([]);
  const [traces, setTraces] = useState<TraceItem[]>([]);
  const [sessions, setSessions] = useState<SessionStreamView | null>(null);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState<string | null>(null);
  const [viewMode, setViewMode] = useState<'graph' | 'table'>('graph');
  const [selectedNode, setSelectedNode] = useState<GraphNode | null>(null);
  const [selectedTrace, setSelectedTrace] = useState<TraceDetail | null>(null);
  const [traceLoading, setTraceLoading] = useState(false);

  const load = useCallback(
    async (signal?: AbortSignal) => {
      setLoading(true);
      setError(null);
      try {
        const loadedGraph = await getGraph(engagementId, signal);
        if (signal?.aborted) {
          return;
        }

        setGraph(loadedGraph);

        const [intentResult, traceResult, sessionResult] =
          await Promise.allSettled([
            listIntents(engagementId, signal),
            listTraces(engagementId, 20, signal),
            getSessions(engagementId, signal)
          ]);
        if (signal?.aborted) {
          return;
        }

        if (intentResult.status === 'fulfilled') {
          setIntents(intentResult.value);
        }

        if (traceResult.status === 'fulfilled') {
          setTraces(traceResult.value.items);
        }

        if (sessionResult.status === 'fulfilled') {
          setSessions(sessionResult.value);
        }
      } catch (caught) {
        if (!signal?.aborted) {
          setError(
            caught instanceof Error
              ? caught.message
              : 'The exploration graph could not be loaded.'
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

  const visibleNodes = useMemo(
    () => (graph ? graph.nodes.slice(0, MAX_VISIBLE_NODES) : []),
    [graph]
  );
  const visibleEdges = useMemo(() => {
    if (!graph) {
      return [];
    }

    const ids = new Set(visibleNodes.map((node) => node.id));
    return graph.nodeEdges
      .filter((edge) => ids.has(edge.fromNodeId) && ids.has(edge.toNodeId))
      .slice(0, MAX_VISIBLE_EDGES);
  }, [graph, visibleNodes]);

  const positions = useMemo(
    () => computeDagLayout(visibleNodes, visibleEdges),
    [visibleNodes, visibleEdges]
  );

  const width = Math.max(
    420,
    ...[...positions.values()].map((position) => position.x + 240),
    420
  );
  const height = Math.max(
    320,
    ...[...positions.values()].map((position) => position.y + 140),
    320
  );

  const nodeLabel = useCallback(
    (id: string): string =>
      graph?.nodes.find((node) => node.id === id)?.label ?? id,
    [graph]
  );

  const selectedAnchors = useMemo(
    () =>
      selectedNode && graph
        ? graph.anchors.filter((anchor) => anchor.nodeId === selectedNode.id)
        : [],
    [graph, selectedNode]
  );

  async function openTrace(trace: TraceItem): Promise<void> {
    setTraceLoading(true);
    try {
      setSelectedTrace(await getTrace(engagementId, trace.id));
    } catch {
      setSelectedTrace(null);
    } finally {
      setTraceLoading(false);
    }
  }

  const intentColumns: ColumnsType<IntentView> = [
    { title: 'Kind', dataIndex: 'kind', key: 'kind' },
    { title: 'Goal', dataIndex: 'goal', key: 'goal' },
    {
      title: 'Status',
      dataIndex: 'status',
      key: 'status',
      render: (value: string) => <StatusBadge status={value} />
    },
    { title: 'Attempts', dataIndex: 'attempts', key: 'attempts' }
  ];

  const traceColumns: ColumnsType<TraceItem> = [
    { title: 'Worker', dataIndex: 'workerId', key: 'workerId' },
    {
      title: 'Tool',
      dataIndex: 'toolName',
      key: 'toolName',
      render: (value: string | null) => value ?? '—'
    },
    {
      title: 'Outcome',
      dataIndex: 'outcome',
      key: 'outcome',
      render: (value: string) => <StatusBadge status={value} />
    },
    {
      title: 'Excerpt',
      dataIndex: 'excerpt',
      key: 'excerpt',
      render: (value: string) => truncate(value, 80)
    },
    {
      title: 'Action',
      key: 'actions',
      render: (_value: unknown, trace) => (
        <Button size="small" loading={traceLoading} onClick={() => void openTrace(trace)}>
          View
        </Button>
      )
    }
  ];

  return (
    <Space orientation="vertical" size="large" style={{ width: '100%' }}>
      <Card aria-label="Exploration graph controls">
        <div
          style={{
            display: 'flex',
            flexWrap: 'wrap',
            alignItems: 'center',
            justifyContent: 'space-between',
            gap: 16
          }}
        >
          <Space wrap aria-label="Legend">
            <Text strong>Legend</Text>
            <Tag color="blue">Goal</Tag>
            <Tag color="gold">Intent</Tag>
            <Tag color="green">Fact</Tag>
            <Tag color="red">Finding</Tag>
            <Text type="secondary" style={{ fontSize: 12 }}>
              Edges: depends-on · supports · contradicts · references · anchored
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
      </Card>

      {loading ? (
        <PageSkeleton rows={4} label="Loading exploration graph…" />
      ) : error !== null ? (
        <Alert type="error" showIcon role="alert" title={error} />
      ) : graph === null || graph.nodes.length === 0 ? (
        <Alert
          type="info"
          showIcon
          title="No exploration nodes recorded yet."
        />
      ) : viewMode === 'table' ? (
        <Card title="Exploration nodes and edges (accessible view)">
          <Table<GraphNode>
            rowKey="id"
            aria-label="Exploration nodes and edges (accessible view)"
            size="small"
            pagination={false}
            dataSource={graph.nodes}
            columns={[
              { title: 'Type', dataIndex: 'type', key: 'type' },
              { title: 'Label', dataIndex: 'label', key: 'label' },
              {
                title: 'Coverage',
                dataIndex: 'coverage',
                key: 'coverage',
                render: (value: string) => <StatusBadge status={value} />
              },
              {
                title: 'Provenance',
                dataIndex: 'provenance',
                key: 'provenance',
                render: (value: string | null) => value ?? '—'
              },
              {
                title: 'Outgoing edges',
                key: 'edges',
                render: (_value: unknown, node) => (
                  <Space wrap size={4}>
                    {graph.nodeEdges
                      .filter((edge) => edge.fromNodeId === node.id)
                      .map((edge) => (
                        <Tag key={edge.id}>
                          {edge.edgeType} → {nodeLabel(edge.toNodeId)}
                        </Tag>
                      ))}
                  </Space>
                )
              }
            ]}
          />
        </Card>
      ) : (
        <>
          {graph.nodes.length > visibleNodes.length ? (
            <Alert
              type="info"
              showIcon
              role="status"
              title={`Showing ${visibleNodes.length} of ${graph.nodes.length} nodes. Use the accessible table for the remainder.`}
            />
          ) : null}
          <Card>
            <GraphCanvas
              width={width}
              height={height}
              ariaLabel={`Exploration graph with ${graph.nodes.length} nodes and ${graph.nodeEdges.length} edges`}
              minimapDots={visibleNodes.flatMap((node) => {
                const position = positions.get(node.id);
                return position ? [{ cx: position.x + 82, cy: position.y + 27 }] : [];
              })}
            >
              {visibleEdges.map((edge) => {
                const from = positions.get(edge.fromNodeId);
                const to = positions.get(edge.toNodeId);
                return from && to ? (
                  <path key={edge.id} className="graph-edge" d={edgePath(from, to)} />
                ) : null;
              })}
              {visibleNodes.map((node) => {
                const position = positions.get(node.id);
                if (!position) {
                  return null;
                }

                const selected = selectedNode?.id === node.id;
                return (
                  <g
                    key={node.id}
                    className={`graph-node${selected ? ' selected' : ''}`}
                    transform={`translate(${position.x},${position.y})`}
                    tabIndex={0}
                    role="button"
                    aria-label={`${node.type}: ${node.label}, ${node.coverage}`}
                    onClick={() => setSelectedNode(node)}
                    onKeyDown={(event) => {
                      if (event.key === 'Enter' || event.key === ' ') {
                        event.preventDefault();
                        setSelectedNode(node);
                      }
                    }}
                  >
                    <rect
                      width={164}
                      height={54}
                      rx={8}
                      className={nodeClass(node.type)}
                    />
                    <text x={10} y={21} className="graph-node-type">
                      {node.type}
                    </text>
                    <text x={10} y={39} className="graph-node-label">
                      {truncate(node.label, 22)}
                    </text>
                  </g>
                );
              })}
            </GraphCanvas>
          </Card>
        </>
      )}

      <Drawer
        title={selectedNode?.label ?? 'Node'}
        open={selectedNode !== null}
        onClose={() => setSelectedNode(null)}
        size={440}
        destroyOnHidden
      >
        {selectedNode ? (
          <Space orientation="vertical" size="middle" style={{ width: '100%' }}>
            <Descriptions column={1} size="small">
              <Descriptions.Item label="Type">{selectedNode.type}</Descriptions.Item>
              <Descriptions.Item label="Coverage">
                <StatusBadge status={selectedNode.coverage} />
              </Descriptions.Item>
              <Descriptions.Item label="Updated">
                {formatUtc(selectedNode.updatedAtUtc)}
              </Descriptions.Item>
            </Descriptions>
            <div>
              <Title level={5}>Provenance</Title>
              <Text>{selectedNode.provenance ?? 'No provenance recorded.'}</Text>
            </div>
            <div>
              <Title level={5}>Anchored assets</Title>
              {selectedAnchors.length === 0 ? (
                <Text type="secondary">No anchored assets.</Text>
              ) : (
                <ul style={{ margin: 0, paddingLeft: 18 }}>
                  {selectedAnchors.map((anchor) => {
                    const asset = graph?.assets.find(
                      (candidate) => candidate.id === anchor.assetId
                    );
                    return (
                      <li key={anchor.id}>
                        <Text code style={{ fontSize: 12 }}>
                          {anchor.assetId}
                        </Text>
                        {asset ? <Text> — {asset.value}</Text> : null}
                      </li>
                    );
                  })}
                </ul>
              )}
            </div>
          </Space>
        ) : null}
      </Drawer>

      <div
        style={{
          display: 'grid',
          gridTemplateColumns: 'repeat(auto-fit, minmax(320px, 1fr))',
          gap: 24
        }}
      >
        <Card title="Intents" aria-label="Intents">
          {intents.length === 0 ? (
            <Text type="secondary">No intents recorded yet.</Text>
          ) : (
            <Table<IntentView>
              rowKey="id"
              size="small"
              pagination={false}
              columns={intentColumns}
              dataSource={intents}
            />
          )}
        </Card>

        <Card title="Sessions" aria-label="Sessions">
          {sessions === null ? (
            <Text type="secondary">No session activity recorded yet.</Text>
          ) : (
            <Space orientation="vertical" size="small" style={{ width: '100%' }}>
              <Text type="secondary">
                {sessions.workers.length} worker(s) · {sessions.mainAgent.length}{' '}
                main-agent events · {sessions.planner.length} planner events
              </Text>
              {sessions.workers.map((worker) => (
                <div key={worker.workerId}>
                  <Text code>{worker.workerId}</Text>{' '}
                  <Text type="secondary">
                    ({worker.eventCount} events
                    {worker.lastSeenUtc
                      ? `, last seen ${formatUtc(worker.lastSeenUtc)}`
                      : ''}
                    )
                  </Text>
                </div>
              ))}
            </Space>
          )}
        </Card>

        <Card title="Traces" aria-label="Traces">
          {traces.length === 0 ? (
            <Text type="secondary">No traces recorded yet.</Text>
          ) : (
            <Table<TraceItem>
              rowKey="id"
              size="small"
              pagination={false}
              columns={traceColumns}
              dataSource={traces}
            />
          )}
        </Card>
      </div>

      <Modal
        title={selectedTrace ? `Trace ${selectedTrace.workerId}` : 'Trace'}
        open={selectedTrace !== null}
        onCancel={() => setSelectedTrace(null)}
        footer={null}
        width={760}
        destroyOnHidden
      >
        {selectedTrace ? (
          <Space orientation="vertical" size="middle" style={{ width: '100%' }}>
            <Descriptions column={2} size="small">
              <Descriptions.Item label="Outcome">
                <StatusBadge status={selectedTrace.outcome} />
              </Descriptions.Item>
              <Descriptions.Item label="Tool">
                {selectedTrace.toolName ?? '—'}
              </Descriptions.Item>
              <Descriptions.Item label="Provenance">
                {selectedTrace.provenance}
              </Descriptions.Item>
              <Descriptions.Item label="Created">
                {formatUtc(selectedTrace.createdAtUtc)}
              </Descriptions.Item>
            </Descriptions>
            <pre
              style={{
                maxHeight: 320,
                overflow: 'auto',
                whiteSpace: 'pre-wrap',
                margin: 0
              }}
            >
              {selectedTrace.content}
            </pre>
          </Space>
        ) : null}
      </Modal>
    </Space>
  );
}
