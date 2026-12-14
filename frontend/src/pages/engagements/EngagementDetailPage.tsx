import { useCallback, useEffect, useState } from 'react';

import {
  Alert,
  App,
  Badge,
  Breadcrumb,
  Button,
  Card,
  Col,
  Input,
  Row,
  Space,
  Table,
  Tabs,
  Tag,
  Typography
} from 'antd';
import type { ColumnsType } from 'antd/es/table';
import { Link, useNavigate, useParams, useSearchParams } from 'react-router-dom';

import { ApiError } from '../../api/client';
import {
  approveApproval,
  approveRoe,
  archiveEngagement,
  clearEngagementStop,
  clearGlobalStop,
  configurePolicy,
  createRoe,
  denyApproval,
  evaluateScope,
  getEngagement,
  listAudit,
  listRoes,
  runAssessmentCycle,
  stopEngagement,
  stopGlobal,
  transitionEngagement
} from '../../api/governance';
import type {
  ApprovalMode,
  ApprovalSummary,
  AuditEntry,
  CreateRoeRequest,
  EngagementDetail,
  RoeSummary
} from '../../api/types';
import { useAuth } from '../../auth/AuthContext';
import BroadcastPanel from '../../components/engagements/BroadcastPanel';
import AssetCoverageTab from '../../components/engagements/tabs/AssetCoverageTab';
import CredentialsTab from '../../components/engagements/tabs/CredentialsTab';
import EngagementFindingsTab from '../../components/engagements/tabs/EngagementFindingsTab';
import ExplorationGraphTab from '../../components/engagements/tabs/ExplorationGraphTab';
import InterceptionApprovalTab from '../../components/engagements/tabs/InterceptionApprovalTab';
import RetestsTab from '../../components/engagements/tabs/RetestsTab';
import SessionsPanel from '../../components/engagements/tabs/SessionsPanel';
import TestAssetsTab from '../../components/engagements/tabs/TestAssetsTab';
import PolicyAndScopePanel from '../../components/engagements/PolicyAndScopePanel';
import ReportsAndExportPanel from '../../components/engagements/ReportsAndExportPanel';
import RoePanel from '../../components/engagements/RoePanel';
import StopAndAuditPanel from '../../components/engagements/StopAndAuditPanel';
import WebAssessmentStepper from '../../components/engagements/WebAssessmentStepper';
import ConfirmActionModal from '../../components/common/ConfirmActionModal';
import PageSkeleton from '../../components/common/PageSkeleton';
import StatusBadge from '../../components/common/StatusBadge';
import { formatUtc, shortId } from '../../lib/format';

const { Title, Text, Paragraph } = Typography;

const WORKSPACE_TABS = [
  { slug: 'sessions', label: 'Sessions' },
  { slug: 'overview', label: 'Overview' },
  { slug: 'exploration-graph', label: 'Exploration graph' },
  { slug: 'broadcast', label: 'Broadcast' },
  { slug: 'findings', label: 'Findings' },
  { slug: 'retests', label: 'Retests' },
  { slug: 'test-assets', label: 'Test assets' },
  { slug: 'credentials', label: 'Credentials' },
  { slug: 'interception-approval', label: 'Interception approval' },
  { slug: 'asset-coverage', label: 'Asset coverage' },
  { slug: 'report', label: 'Report' }
] as const;

type TabSlug = (typeof WORKSPACE_TABS)[number]['slug'];

interface PendingConfirm {
  title: string;
  description?: string;
  confirmLabel: string;
  destructive?: boolean;
  action: () => Promise<void>;
}

function TabPlaceholder({ label }: { label: string }) {
  return (
    <Card title={label}>
      <Paragraph type="secondary">This tab is not available.</Paragraph>
    </Card>
  );
}

export default function EngagementDetailPage() {
  const { id } = useParams<{ id: string }>();
  const engagementId = id ?? '';
  const { session } = useAuth();
  const { message } = App.useApp();
  const navigate = useNavigate();
  const [searchParams, setSearchParams] = useSearchParams();

  const tabParam = searchParams.get('tab');
  const activeTab: TabSlug = WORKSPACE_TABS.some((tab) => tab.slug === tabParam)
    ? (tabParam as TabSlug)
    : 'overview';

  const [detail, setDetail] = useState<EngagementDetail | null>(null);
  const [roes, setRoes] = useState<RoeSummary[]>([]);
  const [audits, setAudits] = useState<AuditEntry[]>([]);
  const [auditLimit, setAuditLimit] = useState(50);
  const [loading, setLoading] = useState(true);
  const [loadError, setLoadError] = useState<string | null>(null);
  const [actionError, setActionError] = useState<string | null>(null);
  const [statusMessage, setStatusMessage] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);
  const [transitionReason, setTransitionReason] = useState('');
  const [approvalDecisionReason, setApprovalDecisionReason] = useState('');
  const [pendingConfirm, setPendingConfirm] = useState<PendingConfirm | null>(null);

  const load = useCallback(
    async (signal?: AbortSignal) => {
      setLoading(true);
      setLoadError(null);
      try {
        const loadedDetail = await getEngagement(engagementId, signal);
        const [loadedRoes, loadedAudits] = await Promise.all([
          listRoes(engagementId, signal),
          listAudit(engagementId, auditLimit, signal)
        ]);
        if (!signal?.aborted) {
          setDetail(loadedDetail);
          setRoes(loadedRoes);
          setAudits(loadedAudits);
        }
      } catch (caught) {
        if (!signal?.aborted) {
          setDetail(null);
          setLoadError(
            caught instanceof ApiError && caught.status === 404
              ? 'The engagement was not found.'
              : caught instanceof Error
                ? caught.message
                : 'The engagement could not be loaded.'
          );
        }
      } finally {
        if (!signal?.aborted) {
          setLoading(false);
        }
      }
    },
    [engagementId, auditLimit]
  );

  useEffect(() => {
    const controller = new AbortController();
    void load(controller.signal);
    return () => controller.abort();
  }, [load]);

  async function execute(action: () => Promise<void>): Promise<void> {
    setBusy(true);
    setActionError(null);
    setStatusMessage(null);
    try {
      await action();
    } catch (caught) {
      setActionError(
        caught instanceof Error ? caught.message : 'The action failed. Please retry.'
      );
      if (caught instanceof ApiError && caught.status === 409) {
        await load();
      }
    } finally {
      setBusy(false);
    }
  }

  function succeed(text: string): void {
    setStatusMessage(text);
    message.success(text);
  }

  async function executeConfirmed(): Promise<void> {
    if (pendingConfirm === null) {
      return;
    }

    await execute(pendingConfirm.action);
  }

  function requestTransition(action: string, confirm: boolean): void {
    const run = async () => {
      await transitionEngagement(
        engagementId,
        action,
        transitionReason.trim() || undefined
      );
      succeed(`Transition '${action}' accepted.`);
      await load();
    };

    if (confirm) {
      setPendingConfirm({
        title: `Confirm '${action}'?`,
        description: `This submits an audited ${action} lifecycle transition for '${detail?.name ?? ''}'.`,
        confirmLabel: `Confirm ${action}`,
        destructive: action === 'abort',
        action: run
      });
      return;
    }

    void execute(run);
  }

  function promptArchive(): void {
    setPendingConfirm({
      title: `Archive '${detail?.name ?? ''}'?`,
      description:
        'Archiving creates an encrypted archive snapshot and removes the engagement from active lists.',
      confirmLabel: 'Archive engagement',
      action: async () => {
        await archiveEngagement(engagementId);
        succeed('Engagement archived.');
        navigate('/engagements');
      }
    });
  }

  const approvalColumns: ColumnsType<ApprovalSummary> = [
    {
      title: 'Requested by',
      dataIndex: 'requestedBy',
      key: 'requestedBy'
    },
    {
      title: 'Action',
      key: 'action',
      render: (_value: unknown, approval) =>
        `${approval.actionClass} / ${approval.actionName}`
    },
    {
      title: 'Target',
      key: 'target',
      render: (_value: unknown, approval) =>
        `${approval.targetHost}:${approval.targetPort}`
    },
    {
      title: 'Reason',
      dataIndex: 'requestReason',
      key: 'requestReason'
    },
    {
      title: 'Expires (UTC)',
      dataIndex: 'expiresAtUtc',
      key: 'expiresAtUtc',
      render: (value: string) => formatUtc(value)
    },
    {
      title: 'Decision',
      key: 'decision',
      render: (_value: unknown, approval) => {
        if (session !== null && approval.requestedBy === session.subject) {
          return <Tag>Self-approval blocked</Tag>;
        }

        return (
          <Space>
            <Button
              size="small"
              disabled={busy}
              onClick={() =>
                void execute(async () => {
                  await approveApproval(approval.id, approvalDecisionReason || undefined);
                  succeed('Approval recorded.');
                  await load();
                })
              }
            >
              Approve
            </Button>
            <Button
              danger
              size="small"
              disabled={busy}
              onClick={() =>
                void execute(async () => {
                  await denyApproval(approval.id, approvalDecisionReason || undefined);
                  succeed('Approval denied.');
                  await load();
                })
              }
            >
              Deny
            </Button>
          </Space>
        );
      }
    }
  ];

  function renderTabContent(): React.ReactNode {
    if (detail === null) {
      return null;
    }

    switch (activeTab) {
      case 'overview':
        return (
          <Space orientation="vertical" size="large" style={{ width: '100%' }}>
            {detail.stop?.isStopped ? (
              <Alert
                type="error"
                showIcon
                role="alert"
                title="Work is stopped"
                description={
                  <>
                    <span>
                      {detail.stop.reason}
                      {detail.stop.scope === 'Global' ? ' (global stop)' : ''}
                    </span>
                    <span style={{ display: 'block', fontSize: 12, marginTop: 4 }}>
                      Stopped by {detail.stop.stoppedBy} at{' '}
                      {detail.stop.stoppedAtUtc
                        ? formatUtc(detail.stop.stoppedAtUtc)
                        : ''}
                    </span>
                  </>
                }
                action={
                  <Button
                    size="small"
                    disabled={busy}
                    onClick={() =>
                      void execute(async () => {
                        await clearEngagementStop(engagementId);
                        succeed('Engagement stop cleared.');
                        await load();
                      })
                    }
                  >
                    Clear stop
                  </Button>
                }
              />
            ) : null}

            <Card title="Lifecycle actions" aria-label="Lifecycle actions">
              <Space orientation="vertical" size="middle" style={{ width: '100%' }}>
                <div>
                  <label htmlFor="transition-reason">Reason (optional)</label>
                  <Input
                    id="transition-reason"
                    value={transitionReason}
                    onChange={(event) => setTransitionReason(event.target.value)}
                    maxLength={1000}
                  />
                </div>
                <Space wrap>
                  <Button
                    type="primary"
                    size="small"
                    disabled={detail.state !== 'Draft' || busy}
                    onClick={() => requestTransition('submit', false)}
                  >
                    Submit for approval
                  </Button>
                  <Button
                    size="small"
                    disabled={detail.state !== 'PendingApproval' || busy}
                    onClick={() => requestTransition('return-for-changes', false)}
                  >
                    Return for changes
                  </Button>
                  <Button
                    type="primary"
                    size="small"
                    disabled={detail.state !== 'PendingApproval' || busy}
                    onClick={() => requestTransition('approve', false)}
                  >
                    Approve engagement
                  </Button>
                  <Button
                    type="primary"
                    size="small"
                    disabled={detail.state !== 'Approved' || busy}
                    onClick={() => requestTransition('start', false)}
                  >
                    Start
                  </Button>
                  <Button
                    size="small"
                    disabled={detail.state !== 'Running' || busy}
                    onClick={() => requestTransition('pause', true)}
                  >
                    Pause
                  </Button>
                  <Button
                    size="small"
                    disabled={detail.state !== 'Paused' || busy}
                    onClick={() => requestTransition('resume', true)}
                  >
                    Resume
                  </Button>
                  <Button
                    size="small"
                    disabled={
                      !(detail.state === 'Running' || detail.state === 'Paused') ||
                      busy
                    }
                    onClick={() => requestTransition('complete', true)}
                  >
                    Complete
                  </Button>
                  <Button
                    danger
                    type="primary"
                    size="small"
                    disabled={
                      detail.state === 'Completed' ||
                      detail.state === 'Aborted' ||
                      busy
                    }
                    onClick={() => requestTransition('abort', true)}
                  >
                    Abort
                  </Button>
                </Space>
              </Space>
            </Card>

            <Row gutter={[24, 24]}>
              <Col xs={24} lg={12}>
                <RoePanel
                  approvedRoe={detail.approvedRoe}
                  roes={roes}
                  currentSubject={session?.subject ?? null}
                  busy={busy}
                  onApprove={async (version) => {
                    await execute(async () => {
                      await approveRoe(engagementId, version);
                      succeed(`RoE v${version} approved.`);
                      await load();
                    });
                  }}
                  onCreate={async (request: CreateRoeRequest) => {
                    await execute(async () => {
                      const created = await createRoe(engagementId, request);
                      succeed(
                        `RoE v${created.version} draft created. Another human must approve it.`
                      );
                      await load();
                    });
                  }}
                />
              </Col>
              <Col xs={24} lg={12}>
                <PolicyAndScopePanel
                  policy={detail.actionPolicy}
                  busy={busy}
                  onSavePolicy={async (modes: Record<string, ApprovalMode>) => {
                    await execute(async () => {
                      await configurePolicy(engagementId, modes);
                      succeed('Action policy saved.');
                      await load();
                    });
                  }}
                  onEvaluateScope={async (host, port) =>
                    evaluateScope(engagementId, host, port)
                  }
                />
              </Col>
            </Row>

            <Card title="Approval queue" aria-label="Approval queue">
              {detail.pendingApprovals.length === 0 ? (
                <Text type="secondary">No pending approvals.</Text>
              ) : (
                <Space orientation="vertical" size="middle" style={{ width: '100%' }}>
                  <div>
                    <label htmlFor="approval-decision-reason">
                      Decision note (optional)
                    </label>
                    <Input
                      id="approval-decision-reason"
                      value={approvalDecisionReason}
                      onChange={(event) =>
                        setApprovalDecisionReason(event.target.value)
                      }
                      maxLength={1000}
                    />
                  </div>
                  <Table<ApprovalSummary>
                    rowKey="id"
                    aria-label="Pending action approvals"
                    size="small"
                    pagination={false}
                    columns={approvalColumns}
                    dataSource={detail.pendingApprovals}
                  />
                </Space>
              )}
            </Card>

            <StopAndAuditPanel
              audits={audits}
              auditLimit={auditLimit}
              busy={busy}
              onAuditLimitChange={setAuditLimit}
              onStopEngagement={async (reason) => {
                await execute(async () => {
                  await stopEngagement(engagementId, reason);
                  succeed('Engagement stopped. Active work is cancelled.');
                  await load();
                });
              }}
              onStopGlobal={async (reason) => {
                await execute(async () => {
                  await stopGlobal(reason);
                  succeed('Global stop activated. All work is cancelled.');
                  await load();
                });
              }}
              onClearGlobalStop={async () => {
                await execute(async () => {
                  await clearGlobalStop();
                  succeed('Global stop cleared.');
                  await load();
                });
              }}
            />
          </Space>
        );
      case 'broadcast':
        return <BroadcastPanel engagementId={engagementId} />;
      case 'report':
        return <ReportsAndExportPanel engagementId={engagementId} />;
      case 'sessions':
        return <SessionsPanel engagementId={engagementId} />;
      case 'exploration-graph':
        return <ExplorationGraphTab engagementId={engagementId} />;
      case 'asset-coverage':
        return <AssetCoverageTab engagementId={engagementId} />;
      case 'findings':
        return <EngagementFindingsTab engagementId={engagementId} />;
      case 'retests':
        return <RetestsTab engagementId={engagementId} />;
      case 'test-assets':
        return <TestAssetsTab engagementId={engagementId} />;
      case 'credentials':
        return <CredentialsTab engagementId={engagementId} />;
      case 'interception-approval':
        return (
          <InterceptionApprovalTab
            engagementId={engagementId}
            onChanged={() => void load()}
          />
        );
      default: {
        const tab = WORKSPACE_TABS.find((candidate) => candidate.slug === activeTab);
        return <TabPlaceholder label={tab?.label ?? activeTab} />;
      }
    }
  }

  if (loading && detail === null) {
    return (
      <main>
        <PageSkeleton cards={2} rows={6} label="Loading engagement…" />
      </main>
    );
  }

  if (detail === null) {
    return (
      <main>
        <Alert
          type="error"
          showIcon
          role="alert"
          title="Could not load engagement"
          description={loadError ?? 'Engagement not found.'}
          action={
            <Button size="small" onClick={() => void load()}>
              Retry
            </Button>
          }
        />
      </main>
    );
  }

  const now = Date.now();
  const roeBanner =
    detail.approvedRoe === null ? (
      <Alert
        type="error"
        showIcon
        role="alert"
        title="No approved RoE"
        description="Work cannot start until another human approves a current Rules of Engagement."
      />
    ) : Date.parse(detail.approvedRoe.validFromUtc) > now ? (
      <Alert
        type="info"
        showIcon
        role="status"
        title="RoE not yet valid"
        description={`Approved v${detail.approvedRoe.version} becomes valid ${formatUtc(detail.approvedRoe.validFromUtc)}.`}
      />
    ) : Date.parse(detail.approvedRoe.validUntilUtc) < now ? (
      <Alert
        type="error"
        showIcon
        role="alert"
        title="RoE expired"
        description={`The approved window ended ${formatUtc(detail.approvedRoe.validUntilUtc)}; start/resume is blocked.`}
      />
    ) : (
      <Alert
        type="success"
        showIcon
        role="status"
        title={`RoE v${detail.approvedRoe.version} active`}
        description={
          <>
            {formatUtc(detail.approvedRoe.validFromUtc)} –{' '}
            {formatUtc(detail.approvedRoe.validUntilUtc)} (
            {detail.approvedRoe.timeZoneId}). Scope enforcement:{' '}
            <strong>Enforced</strong>.
          </>
        }
      />
    );

  const isTerminal = detail.state === 'Completed' || detail.state === 'Aborted';

  return (
    <main>
      <Space orientation="vertical" size="large" style={{ width: '100%' }}>
        <div>
          <Breadcrumb
            items={[
              { title: <Link to="/engagements">Tasks</Link> },
              { title: detail.name }
            ]}
          />
          <div
            style={{
              display: 'flex',
              flexWrap: 'wrap',
              alignItems: 'flex-start',
              justifyContent: 'space-between',
              gap: 16,
              marginTop: 12
            }}
          >
            <div>
              <Space align="center" wrap>
                <Title level={2} style={{ margin: 0 }}>
                  {detail.name}
                </Title>
                <StatusBadge status={detail.state} />
              </Space>
              <Text type="secondary" style={{ fontSize: 12, display: 'block' }}>
                <Text code>{shortId(detail.id)}</Text> · Created{' '}
                {formatUtc(detail.createdAtUtc)} · Updated{' '}
                {formatUtc(detail.updatedAtUtc)}
                {detail.templateId !== null
                  ? ` · Template v${detail.templateVersion ?? ''}`
                  : ''}
              </Text>
              {detail.state === 'Running' ? (
                <Text type="secondary" style={{ fontSize: 12, display: 'block' }}>
                  Active LLM profile: configured per engagement runtime
                </Text>
              ) : null}
            </div>
            <Space wrap>
              {detail.state === 'Running' ? (
                <Button
                  size="small"
                  disabled={busy}
                  onClick={() => requestTransition('pause', true)}
                >
                  Pause
                </Button>
              ) : detail.state === 'Paused' ? (
                <Button
                  size="small"
                  disabled={busy}
                  onClick={() => requestTransition('resume', true)}
                >
                  Resume
                </Button>
              ) : null}
              {isTerminal ? (
                <Button size="small" disabled={busy} onClick={promptArchive}>
                  Archive
                </Button>
              ) : null}
              <Button
                size="small"
                onClick={() =>
                  navigate(`/engagements/${engagementId}/runtime`)
                }
              >
                Runtime
              </Button>
            </Space>
          </div>
          <div style={{ marginTop: 12 }}>{roeBanner}</div>
        </div>

        {statusMessage !== null ? (
          <p role="status" aria-live="polite" className="sr-only">
            {statusMessage}
          </p>
        ) : null}
        {actionError !== null ? (
          <Alert type="error" showIcon role="alert" title={actionError} />
        ) : null}

        {detail.targetUrl ? (
          <WebAssessmentStepper
            detail={detail}
            roes={roes}
            currentSubject={session?.subject ?? null}
            busy={busy}
            onApproveRoe={async (version) => {
              await execute(async () => {
                await approveRoe(engagementId, version);
                succeed(`RoE v${version} approved.`);
                await load();
              });
            }}
            onApproveEngagement={async () => {
              await execute(async () => {
                await transitionEngagement(engagementId, 'approve');
                succeed('Engagement approved.');
                await load();
              });
            }}
            onSubmitEngagement={async () => {
              await execute(async () => {
                await transitionEngagement(engagementId, 'submit');
                succeed('Engagement submitted for approval.');
                await load();
              });
            }}
            onStart={async () => {
              await execute(async () => {
                await transitionEngagement(engagementId, 'start');
                succeed('Assessment started.');
                await load();
              });
            }}
            onRunCycle={async () => {
              await execute(async () => {
                const summary = await runAssessmentCycle(engagementId);
                succeed(
                  `Runner ${summary.status}: ${summary.plannedIntents} planned, ${summary.executedIntents} executed.`
                );
                await load();
              });
            }}
            onStop={async () => {
              await execute(async () => {
                await stopEngagement(engagementId, 'Stopped from web assessment stepper.');
                succeed('Assessment stopped.');
                await load();
              });
            }}
            onOpenTab={(tab) => setSearchParams({ tab }, { replace: true })}
          />
        ) : null}

        <Tabs
          activeKey={activeTab}
          onChange={(key) => setSearchParams({ tab: key }, { replace: true })}
          items={WORKSPACE_TABS.map((tab) => ({
            key: tab.slug,
            label:
              tab.slug === 'interception-approval' &&
              detail.pendingApprovals.length > 0 ? (
                <span>
                  {tab.label}{' '}
                  <Badge count={detail.pendingApprovals.length} size="small" />
                </span>
              ) : (
                tab.label
              ),
            children: renderTabContentFor(tab.slug)
          }))}
        />
      </Space>

      <ConfirmActionModal
        open={pendingConfirm !== null}
        title={pendingConfirm?.title ?? ''}
        description={pendingConfirm?.description}
        confirmLabel={pendingConfirm?.confirmLabel ?? 'Confirm'}
        destructive={pendingConfirm?.destructive ?? false}
        busy={busy}
        onConfirm={() => executeConfirmed()}
        onCancel={() => setPendingConfirm(null)}
      />
    </main>
  );

  function renderTabContentFor(slug: TabSlug): React.ReactNode {
    if (slug !== activeTab) {
      return null;
    }

    return renderTabContent();
  }
}
