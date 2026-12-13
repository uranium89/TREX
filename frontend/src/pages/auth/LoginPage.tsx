import { useState } from 'react';

import {
  Alert,
  Button,
  Card,
  Collapse,
  Form,
  Input,
  Space,
  Typography
} from 'antd';
import { useNavigate, useSearchParams } from 'react-router-dom';

import { ApiError } from '../../api/client';
import { exchangeOidcToken, loginAccount } from '../../api/identity';
import { useAuth } from '../../auth/AuthContext';

const { Title, Paragraph, Text } = Typography;

interface AccountFormValues {
  email: string;
  password: string;
}

interface OidcFormValues {
  idToken: string;
}

export default function LoginPage() {
  const { session, authConfig, refreshSession, logout } = useAuth();
  const navigate = useNavigate();
  const [searchParams] = useSearchParams();
  const [accountForm] = Form.useForm<AccountFormValues>();
  const [oidcForm] = Form.useForm<OidcFormValues>();
  const [error, setError] = useState<string | null>(null);
  const [rateLimited, setRateLimited] = useState(false);
  const [submitting, setSubmitting] = useState(false);

  const queryError = searchParams.get('error');

  async function handleAccountLogin(values: AccountFormValues): Promise<void> {
    setSubmitting(true);
    setError(null);
    setRateLimited(false);
    try {
      await loginAccount(values.email, values.password);
      await refreshSession();
      navigate('/dashboard', { replace: true });
    } catch (caught) {
      if (caught instanceof ApiError && caught.status === 429) {
        setRateLimited(true);
      }

      setError(
        caught instanceof Error ? caught.message : 'Sign-in failed. Please try again.'
      );
    } finally {
      // Credentials never outlive the submit attempt in component state.
      accountForm.resetFields(['password']);
      setSubmitting(false);
    }
  }

  async function handleOidcExchange(values: OidcFormValues): Promise<void> {
    setSubmitting(true);
    setError(null);
    setRateLimited(false);
    try {
      await exchangeOidcToken(values.idToken);
      await refreshSession();
      navigate('/dashboard', { replace: true });
    } catch (caught) {
      setError(
        caught instanceof Error ? caught.message : 'Token sign-in failed. Please try again.'
      );
    } finally {
      oidcForm.resetFields(['idToken']);
      setSubmitting(false);
    }
  }

  async function handleSignOut(): Promise<void> {
    await logout();
  }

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
      <Card style={{ width: '100%', maxWidth: 448 }} aria-labelledby="login-heading">
        <Space orientation="vertical" size="large" style={{ width: '100%' }}>
          <div>
            <Text strong style={{ letterSpacing: '0.2em', fontSize: 12 }}>
              TREX
            </Text>
            <Title id="login-heading" level={2} style={{ marginTop: 8 }}>
              Sign in
            </Title>
            <Paragraph type="secondary">
              Sign in with your TREX account. The session is an HTTP-only cookie; your
              password is never stored in the browser.
            </Paragraph>
          </div>

          {queryError ? (
            <Alert
              type="error"
              showIcon
              role="alert"
              title="Sign-in failed"
              description={queryError}
            />
          ) : null}

          {rateLimited ? (
            <Alert
              type="warning"
              showIcon
              role="alert"
              title="Too many sign-in attempts"
              description="Please wait a moment and try again. Repeated failures may lock the account."
            />
          ) : error !== null ? (
            <Alert type="error" showIcon role="alert" title="Sign-in failed" description={error} />
          ) : null}

          {session !== null ? (
            <Alert
              type="success"
              showIcon
              role="status"
              title={
                <>
                  Signed in as <strong>{session.subject}</strong> in tenant{' '}
                  <strong>{session.tenantId}</strong>.
                </>
              }
              action={
                <Space>
                  <Button
                    type="primary"
                    size="small"
                    onClick={() => navigate('/dashboard')}
                  >
                    Continue to the dashboard
                  </Button>
                  <Button size="small" onClick={() => void handleSignOut()}>
                    Sign out
                  </Button>
                </Space>
              }
            />
          ) : (
            <>
              <Form
                form={accountForm}
                layout="vertical"
                onFinish={(values) => void handleAccountLogin(values)}
                aria-label="Account sign in"
              >
                <Form.Item
                  label="Email"
                  name="email"
                  rules={[{ required: true, type: 'email', message: 'Enter your email.' }]}
                >
                  <Input
                    id="account-email"
                    autoComplete="username"
                    maxLength={320}
                    placeholder="operator@example.com"
                  />
                </Form.Item>
                <Form.Item
                  label="Password"
                  name="password"
                  rules={[{ required: true, message: 'Enter your password.' }]}
                >
                  <Input.Password
                    id="account-password"
                    autoComplete="current-password"
                    maxLength={128}
                  />
                </Form.Item>
                <Button type="primary" htmlType="submit" block loading={submitting}>
                  Sign in
                </Button>
              </Form>

              <Paragraph type="secondary" style={{ fontSize: 12 }}>
                Need help signing in? Ask your administrator for an account or a one-time
                reset token.
              </Paragraph>

              <Collapse
                defaultActiveKey={authConfig?.oidcEnabled ? ['oidc'] : []}
                items={[
                  {
                    key: 'oidc',
                    label: 'Use an OpenID Connect token',
                    children: (
                      <Form
                        form={oidcForm}
                        layout="vertical"
                        onFinish={(values) => void handleOidcExchange(values)}
                      >
                        <Form.Item
                          label="OpenID Connect ID token"
                          name="idToken"
                          help="Paste the token issued by your identity provider. Deployments that use the development header fallback can continue without signing in."
                          rules={[{ required: true, message: 'Paste your ID token.' }]}
                        >
                          <Input.TextArea
                            id="id-token"
                            rows={4}
                            autoComplete="off"
                            spellCheck={false}
                          />
                        </Form.Item>
                        <Button
                          type="default"
                          htmlType="submit"
                          loading={submitting}
                        >
                          Sign in with token
                        </Button>
                      </Form>
                    )
                  }
                ]}
              />
            </>
          )}
        </Space>
      </Card>
    </main>
  );
}
