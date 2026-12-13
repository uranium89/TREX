import { Navigate, Route, Routes } from 'react-router-dom';

import OperatorLayout from './components/layout/OperatorLayout';
import ProtectedRoute from './auth/ProtectedRoute';
import ChangePasswordPage from './pages/auth/ChangePasswordPage';
import LoginPage from './pages/auth/LoginPage';
import AssetSyncPage from './pages/operations/AssetSyncPage';
import AssetsPage from './pages/operations/AssetsPage';
import LlmRecordingPage from './pages/operations/LlmRecordingPage';
import SharedBrowserPage from './pages/operations/SharedBrowserPage';
import ToolExecutionPage from './pages/operations/ToolExecutionPage';
import WorkspacePage from './pages/operations/WorkspacePage';
import ChatPage from './pages/analyst/ChatPage';
import FindingsPage from './pages/analyst/FindingsPage';
import TrafficPage from './pages/analyst/TrafficPage';
import DashboardPage from './pages/DashboardPage';
import EngagementDetailPage from './pages/engagements/EngagementDetailPage';
import RuntimeRedirectPage from './pages/engagements/RuntimeRedirectPage';
import EngagementsPage from './pages/EngagementsPage';
import ErrorPage from './pages/ErrorPage';
import NotFoundPage from './pages/NotFoundPage';
import TemplatesPage from './pages/TemplatesPage';
import SystemAccountsPage from './pages/system/SystemAccountsPage';
import SystemAgentKeysPage from './pages/system/SystemAgentKeysPage';
import SystemAgentsPage from './pages/system/SystemAgentsPage';
import SystemApprovalsPage from './pages/system/SystemApprovalsPage';
import SystemAssetInterceptionPage from './pages/system/SystemAssetInterceptionPage';
import SystemInterceptionRulesPage from './pages/system/SystemInterceptionRulesPage';
import SystemLlmPage from './pages/system/SystemLlmPage';
import SystemLogsPage from './pages/system/SystemLogsPage';
import SystemMcpPage from './pages/system/SystemMcpPage';
import SystemNotificationsPage from './pages/system/SystemNotificationsPage';
import SystemSettingsPage from './pages/system/SystemSettingsPage';
import SystemSkillsPage from './pages/system/SystemSkillsPage';
import SystemToolsPage from './pages/system/SystemToolsPage';

/**
 * Route table for the operator console. Every Blazor route is registered
 * with its React page (M12 migration complete for all operator routes).
 */
export default function AppRouter() {
  return (
    <Routes>
      <Route path="/" element={<Navigate to="/dashboard" replace />} />
      <Route path="/login" element={<LoginPage />} />
      <Route path="/account/password" element={<ChangePasswordPage />} />

      <Route
        element={
          <ProtectedRoute>
            <OperatorLayout />
          </ProtectedRoute>
        }
      >
        <Route path="/dashboard" element={<DashboardPage />} />
        <Route path="/chat" element={<ChatPage />} />
        <Route path="/engagements" element={<EngagementsPage />} />
        <Route
          path="/engagements/:id"
          element={<EngagementDetailPage />}
        />
        <Route path="/engagements/:id/runtime" element={<RuntimeRedirectPage />} />
        <Route path="/templates" element={<TemplatesPage />} />
        <Route path="/findings" element={<FindingsPage />} />
        <Route path="/traffic" element={<TrafficPage />} />
        <Route path="/tool-execution" element={<ToolExecutionPage />} />
        <Route path="/llm-recording" element={<LlmRecordingPage />} />
        <Route path="/assets" element={<AssetsPage />} />
        <Route path="/asset-sync" element={<AssetSyncPage />} />
        <Route path="/workspace" element={<WorkspacePage />} />
        <Route path="/browser" element={<SharedBrowserPage />} />

        <Route path="/system/llm" element={<SystemLlmPage />} />
        <Route path="/system/agents" element={<SystemAgentsPage />} />
        <Route path="/system/mcp" element={<SystemMcpPage />} />
        <Route path="/system/skills" element={<SystemSkillsPage />} />
        <Route path="/system/tools" element={<SystemToolsPage />} />
        <Route path="/system/notifications" element={<SystemNotificationsPage />} />
        <Route
          path="/system/interception-rules"
          element={<SystemInterceptionRulesPage />}
        />
        <Route
          path="/system/asset-interception"
          element={<SystemAssetInterceptionPage />}
        />
        <Route path="/system/approvals" element={<SystemApprovalsPage />} />
        <Route path="/system/accounts" element={<SystemAccountsPage />} />
        <Route path="/system/agent-keys" element={<SystemAgentKeysPage />} />
        <Route path="/system/logs" element={<SystemLogsPage />} />
        <Route path="/system/settings" element={<SystemSettingsPage />} />
      </Route>

      <Route path="/not-found" element={<NotFoundPage />} />
      <Route path="/error" element={<ErrorPage />} />
      <Route path="*" element={<NotFoundPage />} />
    </Routes>
  );
}
