import { Navigate, Route, Routes, useParams } from 'react-router-dom';

import OperatorLayout from './components/layout/OperatorLayout';
import ProtectedRoute from './auth/ProtectedRoute';
import ChangePasswordPage from './pages/auth/ChangePasswordPage';
import LoginPage from './pages/auth/LoginPage';
import DashboardPage from './pages/DashboardPage';
import EngagementsPage from './pages/EngagementsPage';
import ErrorPage from './pages/ErrorPage';
import NotFoundPage from './pages/NotFoundPage';
import PlaceholderPage from './pages/PlaceholderPage';
import TemplatesPage from './pages/TemplatesPage';

/** `/engagements/:id/runtime` redirects into the detail tab (see #225/#226). */
function RuntimeRedirect() {
  const { id } = useParams();
  return <Navigate to={`/engagements/${id ?? ''}?tab=exploration-graph`} replace />;
}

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
        <Route path="/chat" element={<PlaceholderPage title="Chat" />} />
        <Route path="/engagements" element={<EngagementsPage />} />
        <Route
          path="/engagements/:id"
          element={<PlaceholderPage title="Engagement" />}
        />
        <Route path="/engagements/:id/runtime" element={<RuntimeRedirect />} />
        <Route path="/templates" element={<TemplatesPage />} />
        <Route path="/findings" element={<PlaceholderPage title="Findings" />} />
        <Route path="/traffic" element={<PlaceholderPage title="Traffic" />} />
        <Route
          path="/tool-execution"
          element={<PlaceholderPage title="Tool Execution" />}
        />
        <Route
          path="/llm-recording"
          element={<PlaceholderPage title="LLM Recording" />}
        />
        <Route path="/assets" element={<PlaceholderPage title="Assets" />} />
        <Route path="/asset-sync" element={<PlaceholderPage title="Asset Sync" />} />
        <Route path="/workspace" element={<PlaceholderPage title="Workspace" />} />
        <Route path="/browser" element={<PlaceholderPage title="Shared Browser" />} />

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
