import { Navigate, Route, Routes } from 'react-router'
import { NotBuilt } from '../components/NotBuilt'
import { AuthPage } from '../features/auth/AuthPage'
import { useAuthStatus } from '../features/auth/useAuth'
import { HistoryPage, QueuePage } from '../features/activity/ActivityPages'
import { CalendarPage } from '../features/media/MediaPages'
import { BlocklistPage } from '../features/activity/BookActivity'
import { AddBookPage } from '../features/books/AddBookPage'
import { ImportLibraryPage } from '../features/books/ImportLibraryPage'
import { ReadarrPage } from '../features/books/ReadarrPage'
import { BookDetailPage } from '../features/books/BookDetailPage'
import { BooksLibraryPage } from '../features/books/BooksLibraryPage'
import { CustomFormatsPage } from '../features/settings/CustomFormatsPage'
import { TagsPage } from '../features/settings/TagsPage'
import { ImportListsPage } from '../features/settings/ImportListsPage'
import { ProfilesPage } from '../features/settings/ProfilesPage'
import { ProviderSettingsPage } from '../features/settings/ProviderSettingsPage'
import { AddPodcastPage } from '../features/podcasts/AddPodcastPage'
import { PodcastDetailPage } from '../features/podcasts/PodcastDetailPage'
import { PodcastsPage } from '../features/podcasts/PodcastsPage'
import { MediaManagementPage } from '../features/settings/MediaManagementPage'
import { BackupPage, TasksPage } from '../features/system/SystemPages'
import { LogsPage } from '../features/system/LogsPage'
import { UpdatesPage } from '../features/system/UpdatesPage'
import { AuthorDetailPage, AuthorsPage } from '../features/authors/AuthorsPages'
import { SeriesDetailPage, SeriesPage } from '../features/series/SeriesPages'
import { CutoffUnmetPage, MissingPage } from '../features/wanted/WantedPages'
import { GeneralSettingsPage, SettingsIndexPage } from '../features/settings/SettingsPages'
import { settingsSections } from '../features/settings/settingsSections'
import { UiSettingsPage } from '../features/settings/UiSettingsPage'
import { StatisticsPage } from '../features/system/StatisticsPage'
import { StatusPage } from '../features/system/StatusPage'
import { AppShell } from './AppShell'
import { t } from '../i18n'

export function App() {
  const auth = useAuthStatus()

  if (auth.isPending) return null
  if (auth.error) {
    return (
      <p style={{ padding: 24 }}>
        {t('Cannot reach the Pagearr server: {error}', { error: auth.error.message })}
      </p>
    )
  }
  if (auth.data.setupRequired) return <AuthPage mode="setup" />
  if (!auth.data.authenticated) return <AuthPage mode="login" status={auth.data} />

  return (
    <Routes>
      <Route element={<AppShell />}>
        <Route index element={<Navigate to="/books" replace />} />
        <Route path="books" element={<BooksLibraryPage mediaType="book" />} />
        <Route path="books/add" element={<AddBookPage mediaType="book" />} />
        <Route path="books/import" element={<ImportLibraryPage mediaType="book" />} />
        <Route path="books/:id" element={<BookDetailPage />} />
        <Route path="audiobooks" element={<BooksLibraryPage mediaType="audiobook" />} />
        <Route path="audiobooks/add" element={<AddBookPage mediaType="audiobook" />} />
        <Route path="audiobooks/import" element={<ImportLibraryPage mediaType="audiobook" />} />
        <Route path="audiobooks/:id" element={<BookDetailPage />} />
        <Route path="authors" element={<AuthorsPage />} />
        <Route path="authors/:id" element={<AuthorDetailPage />} />
        <Route path="series" element={<SeriesPage />} />
        <Route path="series/:mediaType/:name" element={<SeriesDetailPage />} />
        <Route path="podcasts" element={<PodcastsPage />} />
        <Route path="podcasts/add" element={<AddPodcastPage />} />
        <Route path="podcasts/:id" element={<PodcastDetailPage />} />
        <Route path="calendar" element={<CalendarPage />} />
        <Route path="queue" element={<Navigate to="/activity/queue" replace />} />
        <Route path="activity" element={<Navigate to="/activity/queue" replace />} />
        <Route path="activity/queue" element={<QueuePage />} />
        <Route path="wanted" element={<Navigate to="/wanted/missing" replace />} />
        <Route path="wanted/missing" element={<MissingPage />} />
        <Route path="wanted/cutoffunmet" element={<CutoffUnmetPage />} />
        <Route path="activity/history" element={<HistoryPage />} />
        <Route path="activity/blocklist" element={<BlocklistPage />} />
        <Route path="settings" element={<SettingsIndexPage />} />
        <Route path="settings/general" element={<GeneralSettingsPage />} />
        <Route path="settings/mediamanagement" element={<MediaManagementPage />} />
        <Route path="settings/profiles" element={<ProfilesPage />} />
        <Route path="settings/customformats" element={<CustomFormatsPage />} />
        <Route path="settings/importlists" element={<ImportListsPage />} />
        <Route path="settings/importlists/readarr" element={<ReadarrPage />} />
        <Route path="settings/tags" element={<TagsPage />} />
        <Route path="settings/metadata" element={<ProviderSettingsPage kind="metadata" />} />
        <Route path="settings/indexers" element={<ProviderSettingsPage kind="indexer" />} />
        <Route
          path="settings/downloadclients"
          element={<ProviderSettingsPage kind="downloadclient" />}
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
        <Route path="system/statistics" element={<StatisticsPage />} />
        <Route path="system/tasks" element={<TasksPage />} />
        <Route path="system/backup" element={<BackupPage />} />
        <Route path="system/logs" element={<LogsPage />} />
        <Route path="system/events" element={<LogsPage events />} />
        <Route path="system/updates" element={<UpdatesPage />} />
        <Route
          path="*"
          element={
            <NotBuilt title={t('Page not found')} description={t('This page does not exist.')} />
          }
        />
      </Route>
    </Routes>
  )
}
