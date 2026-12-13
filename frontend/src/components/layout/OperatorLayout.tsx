import { useCallback, useEffect, useState } from 'react';

import {
  ApiOutlined,
  CheckCircleOutlined,
  DashboardOutlined,
  DatabaseOutlined,
  EyeInvisibleOutlined,
  FileTextOutlined,
  FolderOpenOutlined,
  GlobalOutlined,
  KeyOutlined,
  MessageOutlined,
  RobotOutlined,
  SettingOutlined,
  SolutionOutlined,
  StarOutlined,
  StopOutlined,
  SwapOutlined,
  SyncOutlined,
  TeamOutlined,
  ToolOutlined,
  UnorderedListOutlined,
  BugOutlined,
  BulbOutlined,
  BellOutlined
} from '@ant-design/icons';
import { Badge, Layout, Menu, Typography, theme } from 'antd';
import type { MenuProps } from 'antd';
import { Outlet, useLocation, useNavigate } from 'react-router-dom';

import { getPendingApprovalCount } from '../../api/governance';
import GlobalSearchModal from './GlobalSearchModal';
import TopBar from './TopBar';

const { Sider, Header, Content } = Layout;
const { Text } = Typography;

const PENDING_POLL_MS = 60_000;

function selectedKeyFor(pathname: string): string {
  if (pathname.startsWith('/engagements/')) {
    return '/engagements';
  }

  return pathname;
}

export default function OperatorLayout() {
  const { token } = theme.useToken();
  const navigate = useNavigate();
  const location = useLocation();
  const [collapsed, setCollapsed] = useState(false);
  const [searchOpen, setSearchOpen] = useState(false);
  const [pendingApprovals, setPendingApprovals] = useState(0);

  const refreshPending = useCallback(async (signal?: AbortSignal) => {
    try {
      const result = await getPendingApprovalCount(signal);
      if (!signal?.aborted) {
        setPendingApprovals(result.pendingCount);
      }
    } catch {
      // The badge is advisory; navigation must keep working when the API is unavailable.
    }
  }, []);

  useEffect(() => {
    const controller = new AbortController();
    void refreshPending(controller.signal);
    const timer = setInterval(() => void refreshPending(), PENDING_POLL_MS);
    return () => {
      controller.abort();
      clearInterval(timer);
    };
  }, [refreshPending]);

  useEffect(() => {
    function onKeyDown(event: KeyboardEvent): void {
      if ((event.ctrlKey || event.metaKey) && event.key.toLowerCase() === 'k') {
        event.preventDefault();
        setSearchOpen(true);
      }
    }

    window.addEventListener('keydown', onKeyDown);
    return () => window.removeEventListener('keydown', onKeyDown);
  }, []);

  const items: MenuProps['items'] = [
    {
      type: 'group',
      label: 'Functions',
      children: [
        { key: '/dashboard', icon: <DashboardOutlined />, label: 'Dashboard' },
        { key: '/chat', icon: <MessageOutlined />, label: 'Chat' },
        { key: '/engagements', icon: <UnorderedListOutlined />, label: 'Tasks' },
        { key: '/findings', icon: <BugOutlined />, label: 'Findings' },
        { key: '/traffic', icon: <SwapOutlined />, label: 'Traffic' },
        { key: '/tool-execution', icon: <ToolOutlined />, label: 'Tool Execution' },
        { key: '/llm-recording', icon: <BulbOutlined />, label: 'LLM Recording' },
        { key: '/assets', icon: <DatabaseOutlined />, label: 'Assets' },
        { key: '/asset-sync', icon: <SyncOutlined />, label: 'Asset Sync' },
        { key: '/workspace', icon: <FolderOpenOutlined />, label: 'Workspace' },
        { key: '/browser', icon: <GlobalOutlined />, label: 'Shared Browser' }
      ]
    },
    {
      type: 'group',
      label: 'System',
      children: [
        { key: '/system/llm', icon: <SolutionOutlined />, label: 'LLM' },
        { key: '/system/agents', icon: <RobotOutlined />, label: 'Agent' },
        { key: '/system/mcp', icon: <ApiOutlined />, label: 'MCP' },
        { key: '/system/skills', icon: <StarOutlined />, label: 'Skill' },
        { key: '/system/tools', icon: <ToolOutlined />, label: 'Tools' },
        { key: '/system/notifications', icon: <BellOutlined />, label: 'Notifications' },
        {
          key: '/system/interception-rules',
          icon: <StopOutlined />,
          label: 'Interception Rules'
        },
        {
          key: '/system/asset-interception',
          icon: <EyeInvisibleOutlined />,
          label: 'Asset Interception'
        },
        {
          key: '/system/approvals',
          icon: <CheckCircleOutlined />,
          label: (
            <span>
              Approval Records{' '}
              {pendingApprovals > 0 ? (
                <Badge
                  count={pendingApprovals}
                  aria-label={`${pendingApprovals} pending approvals`}
                />
              ) : null}
            </span>
          )
        },
        { key: '/system/accounts', icon: <TeamOutlined />, label: 'Accounts' },
        { key: '/system/agent-keys', icon: <KeyOutlined />, label: 'Agent Keys' },
        { key: '/system/logs', icon: <FileTextOutlined />, label: 'Logs' },
        { key: '/system/settings', icon: <SettingOutlined />, label: 'System Settings' }
      ]
    }
  ];

  return (
    <Layout style={{ minHeight: '100vh' }}>
      <a href="#main" className="skip-link">
        Skip to main content
      </a>
      <Sider
        collapsible
        collapsed={collapsed}
        onCollapse={setCollapsed}
        breakpoint="lg"
        onBreakpoint={(broken) => setCollapsed(broken)}
        width={264}
        aria-label="Operator navigation"
      >
        <div
          style={{
            display: 'flex',
            alignItems: 'center',
            gap: 12,
            padding: '16px',
            cursor: 'pointer'
          }}
          onClick={() => navigate('/dashboard')}
          role="button"
          tabIndex={0}
          onKeyDown={(event) => {
            if (event.key === 'Enter') {
              navigate('/dashboard');
            }
          }}
          aria-label="TREX Operator Console"
        >
          <div
            style={{
              width: 32,
              height: 32,
              borderRadius: 6,
              display: 'flex',
              alignItems: 'center',
              justifyContent: 'center',
              fontWeight: 700,
              fontSize: 12,
              background: 'rgba(255,255,255,0.12)',
              color: '#fff',
              flexShrink: 0
            }}
          >
            TX
          </div>
          {!collapsed ? (
            <div>
              <div style={{ fontWeight: 600, letterSpacing: '0.08em', color: '#fff' }}>
                TREX
              </div>
              <Text style={{ fontSize: 12, color: 'rgba(255,255,255,0.65)' }}>
                Operator console
              </Text>
            </div>
          ) : null}
        </div>
        <Menu
          theme="dark"
          mode="inline"
          selectedKeys={[selectedKeyFor(location.pathname)]}
          items={items}
          onClick={({ key }) => navigate(key)}
        />
      </Sider>
      <Layout>
        <Header
          style={{
            display: 'flex',
            alignItems: 'center',
            padding: '10px 16px',
            height: 'auto',
            lineHeight: 'normal',
            background: token.colorBgContainer,
            borderBottom: `1px solid ${token.colorBorderSecondary}`,
            flexWrap: 'wrap'
          }}
        >
          <TopBar
            collapsed={collapsed}
            onToggleSidebar={() => setCollapsed((current) => !current)}
            onOpenSearch={() => setSearchOpen(true)}
          />
        </Header>
        <Content id="main" tabIndex={-1} style={{ padding: 24 }}>
          <Outlet />
        </Content>
      </Layout>
      <GlobalSearchModal open={searchOpen} onClose={() => setSearchOpen(false)} />
    </Layout>
  );
}
