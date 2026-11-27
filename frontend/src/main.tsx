import React from 'react';
import ReactDOM from 'react-dom/client';
import './styles/raycast.css';
import { LauncherApp } from './apps/LauncherApp';
import { NotesApp } from './apps/NotesApp';
import { SettingsApp } from './apps/SettingsApp';

function RootRouter() {
  const hash = window.location.hash || '#/';
  if (hash.startsWith('#/notes')) return <NotesApp />;
  if (hash.startsWith('#/settings')) return <SettingsApp />;
  return <LauncherApp />;
}

ReactDOM.createRoot(document.getElementById('root')!).render(
  <React.StrictMode>
    <RootRouter />
  </React.StrictMode>
);
