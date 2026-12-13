import { StrictMode } from 'react';

import { App as AntdApp, ConfigProvider } from 'antd';
import { createRoot } from 'react-dom/client';
import { BrowserRouter } from 'react-router-dom';

import App from './App';
import { ThemeProvider, useThemeMode } from './theme/ThemeContext';
import { getTrexTheme } from './theme/trexTheme';

function ThemedApp() {
  const { mode } = useThemeMode();

  return (
    <ConfigProvider theme={getTrexTheme(mode === 'dark')}>
      <AntdApp>
        <BrowserRouter>
          <App />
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
