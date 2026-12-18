import { Navigate, Route, Routes } from 'react-router'
import { NotBuilt } from '../components/NotBuilt'
import { AuthPage } from '../features/auth/AuthPage'
import { useAuthStatus } from '../features/auth/useAuth'
import { HistoryPage, QueuePage } from '../features/activity/ActivityPages'
import { CalendarPage } from '../features/media/MediaPages'
import { BlocklistPage, RemotePathMappings } from '../features/activity/BookActivity'
import { AddBookPage } from '../features/books/AddBookPage'
import { ImportLibraryPage } from '../features/books/ImportLibraryPage'
import { BookDetailPage } from '../features/books/BookDetailPage'
import { BooksLibraryPage } from '../features/books/BooksLibraryPage'
import { ProfilesPage } from '../features/settings/ProfilesPage'
import { ProviderSettingsPage } from '../features/settings/ProviderSettingsPage'
import { AddPodcastPage } from '../features/podcasts/AddPodcastPage'
import { PodcastDetailPage } from '../features/podcasts/PodcastDetailPage'
import { PodcastsPage } from '../features/podcasts/PodcastsPage'
import { MediaManagementPage } from '../features/settings/MediaManagementPage'
import { BackupPage, LogsPage, TasksPage } from '../features/system/SystemPages'
import { GeneralSettingsPage, SettingsIndexPage } from '../features/settings/SettingsPages'
import { settingsSections } from '../features/settings/settingsSections'
import { UiSettingsPage } from '../features/settings/UiSettingsPage'
import { StatusPage } from '../features/system/StatusPage'
import { AppShell } from './AppShell'

const systemPages = [
  {
    path: 'updates',
    title: 'Updates',
    text: 'Release notes and update status. Docker users update by pulling a new image.',
  },
  {
    path: 'events',
    title: 'Events',
    text: 'Warnings and errors are in System > Logs for now; a filtered event view comes later.',
  },
]

export function App() {
  const auth = useAuthStatus()

  if (auth.isPending) return null
  if (auth.error) {
    return <p style={{ padding: 24 }}>Cannot reach the Pagearr server: {auth.error.message}</p>
  }
  if (auth.data.setupRequired) return <AuthPage mode="setup" />
  if (!auth.data.authenticated) return <AuthPage mode="login" status={auth.data} />

  return (
    <Routes>
      <Route element={<AppShell />}>
        <Route index element={<Navigate to="/podcasts" replace />} />
        <Route path="books" element={<BooksLibraryPage mediaType="book" />} />
        <Route path="books/add" element={<AddBookPage mediaType="book" />} />
        <Route path="books/import" element={<ImportLibraryPage mediaType="book" />} />
        <Route path="books/:id" element={<BookDetailPage />} />
        <Route path="audiobooks" element={<BooksLibraryPage mediaType="audiobook" />} />
        <Route path="audiobooks/add" element={<AddBookPage mediaType="audiobook" />} />
        <Route path="audiobooks/import" element={<ImportLibraryPage mediaType="audiobook" />} />
        <Route path="audiobooks/:id" element={<BookDetailPage />} />
        <Route path="podcasts" element={<PodcastsPage />} />
        <Route path="podcasts/add" element={<AddPodcastPage />} />
        <Route path="podcasts/:id" element={<PodcastDetailPage />} />
        <Route path="calendar" element={<CalendarPage />} />
        <Route path="queue" element={<QueuePage />} />
        <Route path="activity/history" element={<HistoryPage />} />
        <Route path="activity/blocklist" element={<BlocklistPage />} />
        <Route path="settings" element={<SettingsIndexPage />} />
        <Route path="settings/general" element={<GeneralSettingsPage />} />
        <Route path="settings/mediamanagement" element={<MediaManagementPage />} />
        <Route path="settings/profiles" element={<ProfilesPage />} />
        <Route path="settings/metadata" element={<ProviderSettingsPage kind="metadata" />} />
        <Route path="settings/indexers" element={<ProviderSettingsPage kind="indexer" />} />
        <Route
          path="settings/downloadclients"
          element={
            <>
              <ProviderSettingsPage kind="downloadclient" />
              <RemotePathMappings />
            </>
          }
        />
        <Route path="settings/ui" element={<UiSettingsPage />} />
        <Route path="settings/connect" element={<ProviderSettingsPage kind="notification" />} />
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
        <Route path="system/tasks" element={<TasksPage />} />
        <Route path="system/backup" element={<BackupPage />} />
        <Route path="system/logs" element={<LogsPage />} />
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
