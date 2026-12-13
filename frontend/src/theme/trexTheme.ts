import { theme } from 'antd';
import type { ThemeConfig } from 'antd';

/**
 * Ant Design theme for TREX, token-first (no internal `.ant-*` overrides).
 * The primary hue and severity palette are ported from the former Blazor
 * host tokens in `src/Trex.Web/wwwroot/css/theme.css` (OKLCH light/dark).
 */
export function getTrexTheme(dark: boolean): ThemeConfig {
  return {
    algorithm: dark ? theme.darkAlgorithm : theme.defaultAlgorithm,
    token: {
      colorPrimary: dark ? '#6aa6ff' : '#2563eb',
      colorInfo: dark ? '#6aa6ff' : '#2563eb',
      colorSuccess: dark ? '#4ade80' : '#16a34a',
      colorWarning: dark ? '#fbbf24' : '#d97706',
      colorError: dark ? '#f87171' : '#dc2626',
      colorBgLayout: dark ? '#14171d' : '#f5f7fa',
      colorBgContainer: dark ? '#1c2027' : '#ffffff',
      borderRadius: 8,
      fontFamily:
        'system-ui, -apple-system, "Segoe UI", Roboto, "Helvetica Neue", Arial, sans-serif'
    }
  };
}
