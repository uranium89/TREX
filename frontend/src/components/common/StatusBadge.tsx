import { Tag } from 'antd';

const SUCCESS_WORDS = new Set([
  'authorized',
  'active',
  'allowed',
  'ok',
  'enabled',
  'passed',
  'verified',
  'running',
  'approved',
  'consumed',
  'completed'
]);

const ERROR_WORDS = new Set([
  'critical',
  'denied',
  'disabled',
  'blocked',
  'failed',
  'error',
  'stopped',
  'rejected',
  'aborted'
]);

const WARNING_WORDS = new Set([
  'high',
  'pending',
  'locked',
  'paused',
  'pendingapproval',
  'approvalrequired'
]);

function colorFor(status: string): string {
  const normalized = status.trim().toLowerCase();
  if (normalized === 'medium') {
    return 'gold';
  }

  if (normalized === 'low' || normalized === 'info') {
    return normalized === 'low' ? 'green' : 'blue';
  }

  if (SUCCESS_WORDS.has(normalized)) {
    return 'success';
  }

  if (ERROR_WORDS.has(normalized)) {
    return 'error';
  }

  if (WARNING_WORDS.has(normalized)) {
    return 'warning';
  }

  if (normalized === 'draft' || normalized === 'expired' || normalized === 'archived') {
    return 'default';
  }

  if (normalized === 'proposed') {
    return 'processing';
  }

  return 'default';
}

interface StatusBadgeProps {
  status: string | null | undefined;
  label?: string;
}

/** Semantic status/severity pill, mirroring `StatusBadge.razor`. */
export default function StatusBadge({ status, label }: StatusBadgeProps) {
  const text = label ?? (status && status.length > 0 ? status : '—');
  const color = status ? colorFor(status) : 'default';

  return <Tag color={color}>{text}</Tag>;
}
