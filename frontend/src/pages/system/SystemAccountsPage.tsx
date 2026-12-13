import { useCallback, useEffect, useState } from 'react';

import {
  Alert,
  App,
  Button,
  Card,
  Checkbox,
  Form,
  Input,
  Modal,
  Space,
  Table,
  Typography
} from 'antd';
import type { ColumnsType } from 'antd/es/table';

import { ApiError } from '../../api/client';
import {
  createAccount,
  issueAccountResetToken,
  listAccounts,
  revokeAccountSessions,
  setAccountEnabled,
  unlockAccount,
  updateAccountRoles
} from '../../api/system';
import { TREX_ROLES } from '../../api/types';
import type { AccountListItem, IssuedResetToken, TrexRole } from '../../api/types';
import ConfirmActionModal from '../../components/common/ConfirmActionModal';
import PageSkeleton from '../../components/common/PageSkeleton';
import StatusBadge from '../../components/common/StatusBadge';
import { formatUtc } from '../../lib/format';

const { Title, Paragraph } = Typography;

interface CreateAccountValues {
  email: string;
  displayName: string;
  password: string;
  roles: string[];
}

function loadErrorText(caught: unknown): string {
  if (caught instanceof ApiError && caught.status === 403) {
    return `403 Forbidden — ${caught.message} (an administrative capability is required.)`;
  }

  return caught instanceof Error ? caught.message : 'Accounts could not be loaded.';
}

export default function SystemAccountsPage() {
  const { message } = App.useApp();
  const [form] = Form.useForm<CreateAccountValues>();
  const [accounts, setAccounts] = useState<AccountListItem[]>([]);
  const [loading, setLoading] = useState(true);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [modalError, setModalError] = useState<string | null>(null);
  const [resetToken, setResetToken] = useState<IssuedResetToken | null>(null);
  const [createOpen, setCreateOpen] = useState(false);
  const [rolesOpen, setRolesOpen] = useState(false);
  const [rolesAccount, setRolesAccount] = useState<AccountListItem | null>(null);
  const [roleDraft, setRoleDraft] = useState<string[]>([]);
  const [confirmAccount, setConfirmAccount] = useState<AccountListItem | null>(null);
  const [confirmKind, setConfirmKind] = useState<'disable' | 'revoke'>('disable');

  const load = useCallback(
    async (signal?: AbortSignal) => {
      setLoading(true);
      setError(null);
      try {
        const result = await listAccounts(signal);
        if (!signal?.aborted) {
          setAccounts(result);
        }
      } catch (caught) {
        if (!signal?.aborted) {
          setError(loadErrorText(caught));
        }
      } finally {
        if (!signal?.aborted) {
          setLoading(false);
        }
      }
    },
    []
  );

  useEffect(() => {
    const controller = new AbortController();
    void load(controller.signal);
    return () => controller.abort();
  }, [load]);

  async function runAction(action: () => Promise<void>): Promise<void> {
    setBusy(true);
    try {
      await action();
      await load();
    } catch (caught) {
      setError(loadErrorText(caught));
    } finally {
      setBusy(false);
    }
  }

  async function handleCreate(values: CreateAccountValues): Promise<void> {
    setBusy(true);
    setModalError(null);
    try {
      await createAccount({
        email: values.email,
        displayName: values.displayName,
        password: values.password,
        roles: values.roles ?? []
      });
      form.resetFields();
      setCreateOpen(false);
      message.success('Account created.');
      await load();
    } catch (caught) {
      setModalError(
        caught instanceof Error ? caught.message : 'The account could not be created.'
      );
    } finally {
      setBusy(false);
    }
  }

  async function handleSaveRoles(): Promise<void> {
    if (rolesAccount === null) {
      return;
    }

    setBusy(true);
    setModalError(null);
    try {
      await updateAccountRoles(rolesAccount.id, roleDraft);
      setRolesOpen(false);
      setRolesAccount(null);
      message.success('Roles updated.');
      await load();
    } catch (caught) {
      setModalError(
        caught instanceof Error ? caught.message : 'Roles could not be saved.'
      );
    } finally {
      setBusy(false);
    }
  }

  async function handleReset(account: AccountListItem): Promise<void> {
    setError(null);
    try {
      setResetToken(await issueAccountResetToken(account.id));
    } catch (caught) {
      setError(loadErrorText(caught));
    }
  }

  async function handleConfirm(): Promise<void> {
    if (confirmAccount === null) {
      return;
    }

    if (confirmKind === 'disable') {
      await runAction(async () => {
        await setAccountEnabled(confirmAccount.id, false);
        message.success('Account disabled.');
      });
    } else {
      await runAction(async () => {
        const revoked = await revokeAccountSessions(confirmAccount.id);
        message.success(`${revoked} session(s) revoked.`);
      });
    }
  }

  const columns: ColumnsType<AccountListItem> = [
    { title: 'Email', dataIndex: 'email', key: 'email' },
    { title: 'Name', dataIndex: 'displayName', key: 'displayName' },
    {
      title: 'Roles',
      dataIndex: 'roles',
      key: 'roles',
      render: (value: string[]) => value.join(', ')
    },
    {
      title: 'Status',
      dataIndex: 'status',
      key: 'status',
      render: (value: string) => <StatusBadge status={value} />
    },
    {
      title: 'Failures / lockout',
      key: 'failures',
      render: (_value: unknown, account) => (
        <span>
          {account.failedLoginCount}
          {account.lockoutEndUtc
            ? ` · until ${formatUtc(account.lockoutEndUtc)}`
            : ''}
        </span>
      )
    },
    {
      title: 'Actions',
      key: 'actions',
      render: (_value: unknown, account) => (
        <Space wrap size="small">
          {account.status === 'Disabled' ? (
            <Button
              size="small"
              disabled={busy}
              onClick={() =>
                void runAction(async () => {
                  await setAccountEnabled(account.id, true);
                  message.success('Account enabled.');
                })
              }
            >
              Enable
            </Button>
          ) : (
            <Button
              danger
              size="small"
              disabled={busy}
              onClick={() => {
                setConfirmAccount(account);
                setConfirmKind('disable');
              }}
            >
              Disable
            </Button>
          )}
          {account.status === 'Locked' ? (
            <Button
              size="small"
              disabled={busy}
              onClick={() =>
                void runAction(async () => {
                  await unlockAccount(account.id);
                  message.success('Account unlocked.');
                })
              }
            >
              Unlock
            </Button>
          ) : null}
          <Button
            size="small"
            onClick={() => {
              setRolesAccount(account);
              setRoleDraft(
                account.roles.filter((role) =>
                  (TREX_ROLES as readonly string[]).includes(role)
                )
              );
              setModalError(null);
              setRolesOpen(true);
            }}
          >
            Roles
          </Button>
          <Button size="small" onClick={() => void handleReset(account)}>
            Reset
          </Button>
          <Button
            danger
            size="small"
            disabled={busy}
            onClick={() => {
              setConfirmAccount(account);
              setConfirmKind('revoke');
            }}
          >
            Revoke sessions
          </Button>
        </Space>
      )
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
              Accounts
            </Title>
            <Paragraph type="secondary" style={{ marginBottom: 0 }}>
              Tenant accounts, roles, lockouts, and one-time reset tokens.
              Passwords are never displayed.
            </Paragraph>
          </div>
          <Space wrap>
            <Button
              type="primary"
              onClick={() => {
                setModalError(null);
                form.setFieldsValue({ roles: ['Operator'] });
                setCreateOpen(true);
              }}
            >
              + Create account
            </Button>
            <Button onClick={() => void load()} disabled={loading}>
              Refresh
            </Button>
          </Space>
        </div>

        {error !== null ? (
          <Alert type="error" showIcon role="alert" title={error} />
        ) : null}

        {resetToken !== null ? (
          <Alert
            type="info"
            showIcon
            role="status"
            title={`One-time reset token for ${resetToken.accountId} (expires ${formatUtc(resetToken.expiresAtUtc)})`}
            description={
              <>
                <pre style={{ margin: '8px 0', whiteSpace: 'pre-wrap' }}>
                  {resetToken.token}
                </pre>
                Give this to the user out-of-band. It is not shown again and is
                stored only as a hash.
              </>
            }
            action={
              <Button size="small" onClick={() => setResetToken(null)}>
                Dismiss
              </Button>
            }
          />
        ) : null}

        {loading ? (
          <PageSkeleton rows={5} label="Loading accounts…" />
        ) : accounts.length === 0 ? (
          <Alert
            type="info"
            showIcon
            title="No accounts for this tenant. Create one to enable account login."
          />
        ) : (
          <Card>
            <Table<AccountListItem>
              rowKey="id"
              aria-label="Tenant accounts"
              columns={columns}
              dataSource={accounts}
              pagination={false}
            />
          </Card>
        )}
      </Space>

      <Modal
        title="Create account"
        open={createOpen}
        onCancel={() => {
          form.resetFields();
          setCreateOpen(false);
        }}
        footer={null}
        destroyOnHidden
      >
        {modalError !== null ? (
          <Alert
            type="error"
            showIcon
            role="alert"
            title={modalError}
            style={{ marginBottom: 16 }}
          />
        ) : null}
        <Form<CreateAccountValues>
          form={form}
          layout="vertical"
          onFinish={(values) => void handleCreate(values)}
        >
          <Form.Item
            label="Email"
            name="email"
            rules={[
              { required: true, type: 'email', message: 'Enter a valid email.' }
            ]}
          >
            <Input maxLength={320} />
          </Form.Item>
          <Form.Item
            label="Display name"
            name="displayName"
            rules={[{ required: true, message: 'Enter a display name.' }]}
          >
            <Input maxLength={200} />
          </Form.Item>
          <Form.Item
            label="Temporary password"
            name="password"
            rules={[{ required: true, message: 'Enter a temporary password.' }]}
          >
            <Input.Password autoComplete="new-password" />
          </Form.Item>
          <Form.Item label="Roles" name="roles">
            <Checkbox.Group
              options={TREX_ROLES.map((role) => ({ label: role, value: role }))}
            />
          </Form.Item>
          <Space>
            <Button
              onClick={() => {
                form.resetFields();
                setCreateOpen(false);
              }}
            >
              Cancel
            </Button>
            <Button type="primary" htmlType="submit" loading={busy}>
              Create
            </Button>
          </Space>
        </Form>
      </Modal>

      <Modal
        title={rolesAccount ? `Roles for ${rolesAccount.email}` : 'Roles'}
        open={rolesOpen}
        onCancel={() => setRolesOpen(false)}
        footer={null}
        destroyOnHidden
        width={480}
      >
        {modalError !== null ? (
          <Alert
            type="error"
            showIcon
            role="alert"
            title={modalError}
            style={{ marginBottom: 16 }}
          />
        ) : null}
        <Checkbox.Group
          value={roleDraft}
          onChange={(values) => setRoleDraft(values.map(String))}
          options={TREX_ROLES.map((role: TrexRole) => ({
            label: role,
            value: role
          }))}
        />
        <Space style={{ marginTop: 16 }}>
          <Button onClick={() => setRolesOpen(false)}>Cancel</Button>
          <Button type="primary" loading={busy} onClick={() => void handleSaveRoles()}>
            Save roles
          </Button>
        </Space>
      </Modal>

      <ConfirmActionModal
        open={confirmAccount !== null}
        title={confirmKind === 'disable' ? 'Disable account' : 'Revoke sessions'}
        description={
          confirmKind === 'disable'
            ? `Disable ${confirmAccount?.email ?? ''}? The user will lose access immediately.`
            : `Revoke all sessions for ${confirmAccount?.email ?? ''}?`
        }
        confirmLabel={confirmKind === 'disable' ? 'Disable' : 'Revoke sessions'}
        destructive
        busy={busy}
        onConfirm={() => handleConfirm()}
        onCancel={() => setConfirmAccount(null)}
      />
    </main>
  );
}
