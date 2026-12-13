import { StrictMode } from 'react';

import { App as AntdApp, ConfigProvider } from 'antd';
import 'antd/dist/reset.css';
import { createRoot } from 'react-dom/client';
import { BrowserRouter } from 'react-router-dom';

import { AuthProvider } from './auth/AuthContext';
import AppRouter from './router';
import './styles.css';
import { ThemeProvider, useThemeMode } from './theme/ThemeContext';
import { getTrexTheme } from './theme/trexTheme';

function ThemedApp() {
  const { mode } = useThemeMode();

  return (
    <ConfigProvider theme={getTrexTheme(mode === 'dark')}>
      <AntdApp>
        <BrowserRouter>
          <AuthProvider>
            <AppRouter />
          </AuthProvider>
        </BrowserRouter>
      </AntdApp>
    </ConfigProvider>
  );
}

const rootElement = document.getElementById('root');
if (rootElement === null) {
  throw new Error('Root element #root was not found.');
}

createRoot(rootElement).render(
  <StrictMode>
    <ThemeProvider>
      <ThemedApp />
    </ThemeProvider>
  </StrictMode>
);
