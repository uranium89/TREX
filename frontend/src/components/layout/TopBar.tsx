import type { MenuProps } from 'antd';
import {
  Avatar,
  Button,
  Dropdown,
  Flex,
  Space,
  Tag,
  Typography
} from 'antd';
import {
  LockOutlined,
  LogoutOutlined,
  MenuFoldOutlined,
  MenuUnfoldOutlined,
  MoonOutlined,
  SearchOutlined,
  SettingOutlined,
  SunOutlined
} from '@ant-design/icons';
import { useNavigate } from 'react-router-dom';

import { useAuth } from '../../auth/AuthContext';
import { useThemeMode } from '../../theme/ThemeContext';

const { Text } = Typography;

interface TopBarProps {
  collapsed: boolean;
  onToggleSidebar: () => void;
  onOpenSearch: () => void;
}

export default function TopBar({
  collapsed,
  onToggleSidebar,
  onOpenSearch
}: TopBarProps) {
  const { session, authConfig, loading, logout } = useAuth();
  const { mode, toggleTheme } = useThemeMode();
  const navigate = useNavigate();

  const showDevelopmentIdentity =
    authConfig?.headerFallbackEnabled === true && session === null;

  const initial =
    session !== null && session.subject.length > 0
      ? session.subject.charAt(0).toUpperCase()
      : '?';

  async function handleSignOut(): Promise<void> {
    await logout();
    navigate('/login', { replace: true });
  }

  const userMenu: MenuProps['items'] = [
    {
      key: 'identity',
      label: (
        <div>
          <div>{session?.subject}</div>
          <Text type="secondary" style={{ fontSize: 12 }}>
            Tenant: {session?.tenantId}
          </Text>
          <div>
            <Text type="secondary" style={{ fontSize: 12 }}>
              Roles: {session?.roles.join(', ') ?? ''}
            </Text>
          </div>
        </div>
      ),
      disabled: true
    },
    { type: 'divider' },
    {
      key: 'change-password',
      icon: <LockOutlined />,
      label: 'Change password',
      onClick: () => navigate('/account/password')
    },
    { type: 'divider' },
    {
      key: 'sign-out',
      icon: <LogoutOutlined />,
      label: 'Sign out',
      onClick: () => void handleSignOut()
    }
  ];

  return (
    <Flex align="center" gap={8} wrap style={{ width: '100%' }}>
      <Button
        type="text"
        icon={collapsed ? <MenuUnfoldOutlined /> : <MenuFoldOutlined />}
        onClick={onToggleSidebar}
        aria-label="Toggle navigation"
      />
      <Button icon={<SearchOutlined />} onClick={onOpenSearch} aria-label="Open quick search">
        Search{' '}
        <kbd
          style={{
            marginLeft: 8,
            border: '1px solid',
            borderRadius: 4,
            padding: '0 6px',
            fontSize: 11
          }}
        >
          Ctrl K
        </kbd>
      </Button>
      <Button
        type="text"
        icon={<SettingOutlined />}
        onClick={() => navigate('/system/settings')}
        aria-label="System settings"
      />

      <div style={{ flex: 1 }} />

      {showDevelopmentIdentity ? (
        <Tag className="dev-identity-badge">Development identity</Tag>
      ) : null}

      <Button
        type="text"
        icon={mode === 'dark' ? <SunOutlined /> : <MoonOutlined />}
        onClick={toggleTheme}
        aria-label="Toggle light and dark theme"
      />

      {loading ? (
        <Text type="secondary" role="status">
          Checking session…
        </Text>
      ) : session === null ? (
        <Button onClick={() => navigate('/login')}>Sign in</Button>
      ) : (
        <Dropdown menu={{ items: userMenu }} placement="bottomRight">
          <Button type="text" aria-label="User menu">
            <Space align="center">
              <Avatar size="small">{initial}</Avatar>
              <span>{session.subject}</span>
            </Space>
          </Button>
        </Dropdown>
      )}
    </Flex>
  );
}
