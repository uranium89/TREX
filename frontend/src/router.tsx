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
import PlaceholderPage from './pages/PlaceholderPage';
import TemplatesPage from './pages/TemplatesPage';

/**
 * Route table for the operator console. Every Blazor route is registered;
 * pages not yet migrated render a placeholder until their M12 issue lands.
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

        <Route path="/system/llm" element={<PlaceholderPage title="LLM" />} />
        <Route path="/system/agents" element={<PlaceholderPage title="Agent" />} />
        <Route path="/system/mcp" element={<PlaceholderPage title="MCP" />} />
        <Route path="/system/skills" element={<PlaceholderPage title="Skill" />} />
        <Route path="/system/tools" element={<PlaceholderPage title="Tools" />} />
        <Route
          path="/system/notifications"
          element={<PlaceholderPage title="Notifications" />}
        />
        <Route
          path="/system/interception-rules"
          element={<PlaceholderPage title="Interception Rules" />}
        />
        <Route
          path="/system/asset-interception"
          element={<PlaceholderPage title="Asset Interception" />}
        />
        <Route
          path="/system/approvals"
          element={<PlaceholderPage title="Approval Records" />}
        />
        <Route path="/system/accounts" element={<PlaceholderPage title="Accounts" />} />
        <Route
          path="/system/agent-keys"
          element={<PlaceholderPage title="Agent Keys" />}
        />
        <Route path="/system/logs" element={<PlaceholderPage title="Logs" />} />
        <Route
          path="/system/settings"
          element={<PlaceholderPage title="System Settings" />}
        />
      </Route>

      <Route path="/not-found" element={<NotFoundPage />} />
      <Route path="/error" element={<ErrorPage />} />
      <Route path="*" element={<NotFoundPage />} />
    </Routes>
  );
}
