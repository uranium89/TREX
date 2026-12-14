import { useCallback, useEffect, useState } from 'react';

import {
  Alert,
  Button,
  Card,
  Col,
  Descriptions,
  Row,
  Space,
  Statistic,
  Steps,
  Tag,
  Typography
} from 'antd';

import { getRunnerStatus } from '../../api/governance';
import type {
  EngagementDetail,
  RoeSummary,
  RunnerStatusView
} from '../../api/types';
import { formatUtc } from '../../lib/format';
import ConfirmActionModal from '../common/ConfirmActionModal';
import StatusBadge from '../common/StatusBadge';

const { Text } = Typography;

interface PendingConfirm {
  title: string;
  description?: string;
  confirmLabel: string;
  destructive?: boolean;
  action: () => Promise<void>;
}

export default function WebAssessmentStepper({
  detail,
  roes,
  currentSubject,
  busy,
  onApproveRoe,
  onApproveEngagement,
  onSubmitEngagement,
  onStart,
  onRunCycle,
  onStop,
  onOpenTab
}: {
  detail: EngagementDetail;
  roes: RoeSummary[];
  currentSubject: string | null;
  busy: boolean;
  onApproveRoe: (version: number) => Promise<void>;
  onApproveEngagement: () => Promise<void>;
  onSubmitEngagement: () => Promise<void>;
  onStart: () => Promise<void>;
  onRunCycle: () => Promise<void>;
  onStop: () => Promise<void>;
  onOpenTab: (tab: 'findings' | 'report' | 'sessions') => void;
}) {
  const [status, setStatus] = useState<RunnerStatusView | null>(null);
  const [statusError, setStatusError] = useState<string | null>(null);
  const [pendingConfirm, setPendingConfirm] = useState<PendingConfirm | null>(null);

  const loadStatus = useCallback(
    async (signal?: AbortSignal) => {
      try {
        const loaded = await getRunnerStatus(detail.id, signal);
        if (!signal?.aborted) {
          setStatus(loaded);
          setStatusError(null);
        }
      } catch (caught) {
        if (!signal?.aborted) {
          setStatusError(
            caught instanceof Error ? caught.message : 'Runner status is unavailable.'
          );
        }
      }
    },
    [detail.id]
  );

  useEffect(() => {
    if (detail.state !== 'Running') {
      return undefined;
    }

    const controller = new AbortController();
    void loadStatus(controller.signal);
    const timer = window.setInterval(() => {
      void loadStatus(controller.signal);
    }, 5000);
    return () => {
      controller.abort();
      window.clearInterval(timer);
    };
  }, [detail.state, loadStatus]);

  const draftRoe =
    roes.find((roe) => roe.status === 'Draft') ?? roes[0] ?? null;
  const isSelf = draftRoe !== null && currentSubject === draftRoe.createdBy;
  const isTerminal = detail.state === 'Completed' || detail.state === 'Aborted';
  const current = isTerminal
    ? 4
    : detail.state === 'Running' || detail.state === 'Paused'
      ? 3
      : detail.state === 'Approved'
        ? 2
        : 1;

  function confirmAction(action: PendingConfirm): void {
    setPendingConfirm(action);
  }

  const targetSummary = (
    <Descriptions size="small" column={1} bordered style={{ marginBottom: 16 }}>
      <Descriptions.Item label="Target URL">
        <Text code>{detail.targetUrl}</Text>
      </Descriptions.Item>
      <Descriptions.Item label="RoE scope">
        {draftRoe === null ? (
          <Text type="secondary">No Rules of Engagement yet.</Text>
        ) : (
          <Space wrap>
            {draftRoe.allowRules.map((rule) => (
              <Tag key={rule} color="blue">
                {rule}
              </Tag>
            ))}
            {draftRoe.permittedActionClasses.map((action) => (
              <Tag key={action}>{action}</Tag>
            ))}
          </Space>
        )}
      </Descriptions.Item>
      <Descriptions.Item label="RoE window">
        {draftRoe === null
          ? '—'
          : `${formatUtc(draftRoe.validFromUtc)} – ${formatUtc(draftRoe.validUntilUtc)}`}
      </Descriptions.Item>
    </Descriptions>
  );

  const steps = [
    {
      title: 'Target & RoE',
      description: detail.targetUrl ?? 'Target URL',
      content: null
    },
    {
      title: 'Independent approval',
      description: 'A second authorized reviewer',
      content: (
        <Space orientation="vertical" style={{ width: '100%' }}>
          {draftRoe !== null ? (
            <Space wrap>
              <StatusBadge status={draftRoe.status} />
              <Text type="secondary">
                RoE v{draftRoe.version} by {draftRoe.createdBy}
              </Text>
            </Space>
          ) : null}
          {isSelf ? (
            <Alert
              type="warning"
              showIcon
              title="You created this draft"
              description="A second authorized reviewer must approve the Rules of Engagement and the engagement."
            />
          ) : (
            <Space wrap>
              {draftRoe?.status === 'Draft' ? (
                <Button
                  type="primary"
                  size="small"
                  disabled={busy}
                  onClick={() =>
                    confirmAction({
                      title: `Approve RoE v${draftRoe.version}?`,
                      description:
                        'Approving freezes this scope, action classes, rate limits, and validity window.',
                      confirmLabel: 'Approve RoE',
                      action: () => onApproveRoe(draftRoe.version)
                    })
                  }
                >
                  Approve RoE
                </Button>
              ) : null}
              {detail.state === 'PendingApproval' ? (
                <Button
                  size="small"
                  disabled={busy}
                  onClick={() =>
                    confirmAction({
                      title: 'Approve the engagement?',
                      description: 'This records your independent lifecycle approval.',
                      confirmLabel: 'Approve engagement',
                      action: onApproveEngagement
                    })
                  }
                >
                  Approve engagement
                </Button>
              ) : null}
              {detail.state === 'Draft' ? (
                <Button
                  size="small"
                  disabled={busy}
                  onClick={() =>
                    confirmAction({
                      title: 'Submit the engagement for approval?',
                      description: 'A reviewer must then approve the RoE and the engagement.',
                      confirmLabel: 'Submit for approval',
                      action: onSubmitEngagement
                    })
                  }
                >
                  Submit for approval
                </Button>
              ) : null}
            </Space>
          )}
        </Space>
      )
    },
    {
      title: 'Ready',
      description: 'Approved and authorized',
      content: (
        <Space wrap>
          <Button
            type="primary"
            size="small"
            disabled={busy || detail.state !== 'Approved'}
            onClick={() =>
              confirmAction({
                title: 'Start the assessment?',
                description:
                  'Work begins only inside the approved RoE window and remains subject to scope, policy, and stop controls.',
                confirmLabel: 'Start assessment',
                action: onStart
              })
            }
          >
            Start Assessment
          </Button>
          {detail.state !== 'Approved' ? (
            <Text type="secondary">Available once the engagement is Approved.</Text>
          ) : null}
        </Space>
      )
    },
    {
      title: 'Running',
      description: 'Governed scan progress',
      content: (
        <Space orientation="vertical" style={{ width: '100%' }} size="middle">
          {statusError !== null ? (
            <Alert type="warning" showIcon title={statusError} />
          ) : null}
          <Row gutter={[12, 12]}>
            <Col span={6}>
              <Statistic title="Pending intents" value={status?.pendingIntents ?? 0} />
            </Col>
            <Col span={6}>
              <Statistic title="Running intents" value={status?.runningIntents ?? 0} />
            </Col>
            <Col span={6}>
              <Statistic title="Completed" value={status?.completedIntents ?? 0} />
            </Col>
            <Col span={6}>
              <Statistic title="Failed" value={status?.failedIntents ?? 0} />
            </Col>
            <Col span={6}>
              <Statistic title="Captured flows" value={status?.capturedFlowsCount ?? 0} />
            </Col>
            <Col span={6}>
              <Statistic title="Proposed findings" value={status?.proposedFindingsCount ?? 0} />
            </Col>
          </Row>
          <Space wrap>
            <Button size="small" disabled={busy} onClick={() => void loadStatus()}>
              Refresh status
            </Button>
            <Button
              size="small"
              disabled={busy || detail.state !== 'Running'}
              onClick={() => void onRunCycle()}
            >
              Run Step Now
            </Button>
            <Button
              danger
              size="small"
              disabled={busy || detail.state !== 'Running'}
              onClick={() =>
                confirmAction({
                  title: 'Stop the assessment?',
                  description:
                    'A stop control cancels in-flight work immediately. It must be cleared before work resumes.',
                  confirmLabel: 'Stop assessment',
                  destructive: true,
                  action: onStop
                })
              }
            >
              Stop Assessment
            </Button>
            <Button size="small" onClick={() => onOpenTab('findings')}>
              Open findings
            </Button>
            <Button size="small" onClick={() => onOpenTab('sessions')}>
              Open sessions
            </Button>
          </Space>
        </Space>
      )
    },
    {
      title: 'Completed',
      description: 'Review results',
      content: (
        <Space wrap>
          <Button size="small" onClick={() => onOpenTab('findings')}>
            Review findings
          </Button>
          <Button size="small" onClick={() => onOpenTab('report')}>
            Open report
          </Button>
        </Space>
      )
    }
  ];

  return (
    <Card
      title="Web assessment"
      aria-label="Web assessment progress"
      extra={<StatusBadge status={detail.state} />}
    >
      {targetSummary}
      <Steps
        current={current}
        size="small"
        items={steps.map((step) => ({
          title: step.title,
          description: step.description
        }))}
        style={{ marginBottom: 24 }}
      />
      <div aria-live="polite">{steps[current]?.content}</div>
      <ConfirmActionModal
        open={pendingConfirm !== null}
        title={pendingConfirm?.title ?? ''}
        description={pendingConfirm?.description}
        confirmLabel={pendingConfirm?.confirmLabel ?? 'Confirm'}
        destructive={pendingConfirm?.destructive ?? false}
        busy={busy}
        onConfirm={async () => {
          if (pendingConfirm !== null) {
            await pendingConfirm.action();
          }
        }}
        onCancel={() => setPendingConfirm(null)}
      />
    </Card>
  );
}
