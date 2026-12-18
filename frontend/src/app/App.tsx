import { Navigate, Route, Routes } from 'react-router'
import { NotBuilt } from '../components/NotBuilt'
import { AuthPage } from '../features/auth/AuthPage'
import { useAuthStatus } from '../features/auth/useAuth'
import {
  AudiobooksPage,
  BlocklistPage,
  BooksPage,
  CalendarPage,
  HistoryPage,
  PodcastsPage,
  QueuePage,
} from '../features/media/MediaPages'
import { GeneralSettingsPage, SettingsIndexPage } from '../features/settings/SettingsPages'
import { settingsSections } from '../features/settings/settingsSections'
import { StatusPage } from '../features/system/StatusPage'
import { AppShell } from './AppShell'

const systemPages = [
  {
    path: 'tasks',
    title: 'Tasks',
    text: 'Scheduled and running tasks will be listed here with the background job system.',
  },
  {
    path: 'backup',
    title: 'Backup',
    text: 'Scheduled and manual backups of the database and settings, with restore.',
  },
  {
    path: 'updates',
    title: 'Updates',
    text: 'Release notes and update status. Docker users update by pulling a new image.',
  },
  {
    path: 'events',
    title: 'Events',
    text: 'Important application events, such as failed imports and provider errors.',
  },
  { path: 'logs', title: 'Logs', text: 'Log files and downloadable diagnostics.' },
]

export function App() {
  const auth = useAuthStatus()

  if (auth.isPending) return null
  if (auth.error) {
    return <p style={{ padding: 24 }}>Cannot reach the Pagearr server: {auth.error.message}</p>
  }
  if (auth.data.setupRequired) return <AuthPage mode="setup" />
  if (!auth.data.authenticated) return <AuthPage mode="login" />

  return (
    <Routes>
      <Route element={<AppShell />}>
        <Route index element={<Navigate to="/books" replace />} />
        <Route path="books" element={<BooksPage />} />
        <Route path="audiobooks" element={<AudiobooksPage />} />
        <Route path="podcasts" element={<PodcastsPage />} />
        <Route path="calendar" element={<CalendarPage />} />
        <Route path="queue" element={<QueuePage />} />
        <Route path="activity/history" element={<HistoryPage />} />
        <Route path="activity/blocklist" element={<BlocklistPage />} />
        <Route path="settings" element={<SettingsIndexPage />} />
        <Route path="settings/general" element={<GeneralSettingsPage />} />
        {settingsSections
          .filter((s) => !s.ready)
          .map((s) => (
            <Route
              key={s.to}
              path={`settings/${s.to}`}
              element={<NotBuilt title={s.title} description={s.text} />}
            />
          ))}
        <Route path="system/status" element={<StatusPage />} />
        {systemPages.map((p) => (
          <Route
            key={p.path}
            path={`system/${p.path}`}
            element={<NotBuilt title={p.title} description={p.text} />}
          />
        ))}
        <Route
          path="*"
          element={<NotBuilt title="Page not found" description="This page does not exist." />}
        />
      </Route>
    </Routes>
  )
}
