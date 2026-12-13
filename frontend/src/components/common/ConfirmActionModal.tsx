import type { ReactNode } from 'react';

import { Modal } from 'antd';

interface ConfirmActionModalProps {
  open: boolean;
  title: string;
  description?: string;
  confirmLabel?: string;
  cancelLabel?: string;
  destructive?: boolean;
  busy?: boolean;
  onConfirm: () => void | Promise<void>;
  onCancel: () => void;
  children?: ReactNode;
}

/**
 * Two-step confirmation for lifecycle/destructive actions, mirroring
 * `ConfirmActionDialog.razor`: optional children (e.g. a reason input),
 * busy state blocks dismissal, destructive confirms use a danger button.
 */
export default function ConfirmActionModal({
  open,
  title,
  description,
  confirmLabel = 'Confirm',
  cancelLabel = 'Cancel',
  destructive = false,
  busy = false,
  onConfirm,
  onCancel,
  children
}: ConfirmActionModalProps) {
  async function handleConfirm(): Promise<void> {
    await onConfirm();
    onCancel();
  }

  return (
    <Modal
      open={open}
      title={title}
      onOk={() => void handleConfirm()}
      onCancel={() => {
        if (!busy) {
          onCancel();
        }
      }}
      okText={confirmLabel}
      cancelText={cancelLabel}
      okButtonProps={{ danger: destructive, loading: busy }}
      cancelButtonProps={{ disabled: busy }}
      closable={!busy}
      mask={{ closable: !busy }}
      destroyOnHidden
    >
      {description ? <p>{description}</p> : null}
      {children}
    </Modal>
  );
}
