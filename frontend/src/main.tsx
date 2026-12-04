import React from 'react';
import ReactDOM from 'react-dom/client';
import './styles/raycast.css';
import { LauncherApp } from './apps/LauncherApp';
import { NotesApp } from './apps/NotesApp';
import { SettingsApp } from './apps/SettingsApp';
import { WidgetApp } from './apps/WidgetApp';

class ErrorBoundary extends React.Component<
  { children: React.ReactNode },
  { error: Error | null }
> {
  constructor(props: { children: React.ReactNode }) {
    super(props);
    this.state = { error: null };
  }

  static getDerivedStateFromError(error: Error) {
    return { error };
  }

  render() {
    if (this.state.error) {
      return (
        <div
          style={{
            padding: 24,
            color: '#f4f4f5',
            background: '#18181b',
            height: '100vh',
            fontFamily: 'system-ui, sans-serif',
            display: 'flex',
            flexDirection: 'column',
            gap: 12,
          }}
        >
          <div style={{ fontSize: 16, fontWeight: 600, color: '#ff6363' }}>
            UI Render Error
          </div>
          <pre
            style={{
              margin: 0,
              padding: 12,
              background: '#111114',
              borderRadius: 8,
              fontSize: 12,
              whiteSpace: 'pre-wrap',
              overflow: 'auto',
              flex: 1,
            }}
          >
            {this.state.error.message}
            {'\n'}
            {this.state.error.stack}
          </pre>
          <button
            onClick={() => window.location.reload()}
            style={{
              alignSelf: 'flex-start',
              padding: '8px 14px',
              borderRadius: 8,
              border: 'none',
              background: '#ff6363',
              color: '#fff',
              cursor: 'pointer',
              fontWeight: 600,
            }}
          >
            Reload
          </button>
        </div>
      );
    }
    return this.props.children;
  }
}

function RootRouter() {
  const hash = window.location.hash || '#/';
  if (hash.startsWith('#/notes')) return <NotesApp />;
  if (hash.startsWith('#/settings')) return <SettingsApp />;
  if (hash.startsWith('#/widget')) return <WidgetApp />;
  return <LauncherApp />;
}

ReactDOM.createRoot(document.getElementById('root')!).render(
  <React.StrictMode>
    <ErrorBoundary>
      <RootRouter />
    </ErrorBoundary>
  </React.StrictMode>
);
