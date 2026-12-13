import { useState } from 'react';

import { Alert, Button, Card, Form, Input, Space, Typography } from 'antd';
import { Link, useNavigate } from 'react-router-dom';

import { changePassword } from '../../api/identity';
import { useAuth, useHasDevFallbackIdentity } from '../../auth/AuthContext';

const { Title, Paragraph } = Typography;

interface ChangePasswordValues {
  currentPassword: string;
  newPassword: string;
  confirmPassword: string;
}

export default function ChangePasswordPage() {
  const { session, loading, refreshSession } = useAuth();
  const hasDevFallback = useHasDevFallbackIdentity();
  const navigate = useNavigate();
  const [form] = Form.useForm<ChangePasswordValues>();
  const [error, setError] = useState<string | null>(null);
  const [status, setStatus] = useState<string | null>(null);
  const [submitting, setSubmitting] = useState(false);

  async function handleSubmit(values: ChangePasswordValues): Promise<void> {
    setSubmitting(true);
    setError(null);
    setStatus(null);
    try {
      await changePassword(values.currentPassword, values.newPassword);
      await refreshSession();
      setStatus(
        'Password changed. Other sessions were revoked; this browser has a fresh session.'
      );
      form.resetFields();
    } catch (caught) {
      setError(
        caught instanceof Error ? caught.message : 'Password change failed. Please try again.'
      );
    } finally {
      setSubmitting(false);
    }
  }

  const needsSignIn = !loading && session === null && !hasDevFallback;

  return (
    <main
      style={{
        minHeight: '70vh',
        display: 'flex',
        alignItems: 'center',
        justifyContent: 'center',
        padding: '32px 16px'
      }}
    >
      <Card
        style={{ width: '100%', maxWidth: 448 }}
        aria-labelledby="change-password-heading"
      >
        <Space orientation="vertical" size="large" style={{ width: '100%' }}>
          <div>
            <Title id="change-password-heading" level={2} style={{ margin: 0 }}>
              Change password
            </Title>
            <Paragraph type="secondary">
              Other sessions are revoked. This browser receives a fresh session after the
              change.
            </Paragraph>
          </div>

          {status !== null ? (
            <Alert type="success" showIcon role="status" title={status} />
          ) : null}
          {error !== null ? (
            <Alert type="error" showIcon role="alert" title={error} />
          ) : null}

          {needsSignIn ? (
            <Alert
              type="info"
              showIcon
              title={
                <>
                  You need to <Link to="/login">sign in</Link> before changing your
                  password.
                </>
              }
            />
          ) : (
            <Form
              form={form}
              layout="vertical"
              onFinish={(values) => void handleSubmit(values)}
            >
              <Form.Item
                label="Current password"
                name="currentPassword"
                rules={[{ required: true, message: 'Enter your current password.' }]}
              >
                <Input.Password
                  id="current-password"
                  autoComplete="current-password"
                  maxLength={128}
                />
              </Form.Item>
              <Form.Item
                label="New password"
                name="newPassword"
                extra="At least 12 characters, three character classes."
                rules={[
                  { required: true, message: 'Enter a new password.' },
                  { min: 12, message: 'Use at least 12 characters.' },
                  { max: 128, message: 'Use at most 128 characters.' }
                ]}
              >
                <Input.Password
                  id="new-password"
                  autoComplete="new-password"
                  minLength={12}
                  maxLength={128}
                />
              </Form.Item>
              <Form.Item
                label="Confirm new password"
                name="confirmPassword"
                dependencies={['newPassword']}
                rules={[
                  { required: true, message: 'Confirm your new password.' },
                  ({ getFieldValue }) => ({
                    validator(_rule, value: string | undefined) {
                      if (!value || getFieldValue('newPassword') === value) {
                        return Promise.resolve();
                      }

                      return Promise.reject(new Error('Passwords do not match.'));
                    }
                  })
                ]}
              >
                <Input.Password
                  id="confirm-password"
                  autoComplete="new-password"
                  minLength={12}
                  maxLength={128}
                />
              </Form.Item>
              <Space>
                <Button type="primary" htmlType="submit" loading={submitting}>
                  Change password
                </Button>
                <Button onClick={() => navigate('/dashboard')}>Cancel</Button>
              </Space>
            </Form>
          )}
        </Space>
      </Card>
    </main>
  );
}
