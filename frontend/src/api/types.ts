export type AuthStatus = {
  setupRequired: boolean
  authenticated: boolean
  username: string | null
  method: 'forms' | 'basic' | 'oidc' | 'external'
  oidcEnabled: boolean
  oidcButtonLabel: string | null
  /** False after a password-free first run until a user is created. */
  hasUsers: boolean
  /** No user exists and this request is not from the local network: nobody can sign in from here. */
  localOnly: boolean
}

export type SystemStatus = {
  version: string
  runtimeVersion: string
  osDescription: string
  architecture: string
  isDocker: boolean
  configFolder: string
  databaseType: string
  databaseVersion: string
  migrationVersion: number
  startTime: string
}

export type HostConfig = { apiKey: string }

export type MediaType = 'book' | 'audiobook' | 'podcast'

export type RootFolder = {
  id: number
  path: string
  mediaType: MediaType
  accessible: boolean
  freeSpace: number | null
  totalSpace: number | null
}

export type Podcast = {
  id: number
  title: string
  feedUrl: string
  websiteUrl: string | null
  author: string | null
  description: string | null
  language: string | null
  path: string
  monitored: boolean
  monitorNewEpisodes: boolean
  keepEpisodes: number
  added: string
  lastRefresh: string | null
  lastRefreshError: string | null
  episodeCount: number
  episodeFileCount: number
  monitoredMissingCount: number
  sizeOnDisk: number
  latestEpisode: string | null
}

export type Episode = {
  id: number
  podcastId: number
  title: string
  description: string | null
  publishDate: string | null
  durationSeconds: number | null
  enclosureUrl: string | null
  enclosureLength: number | null
  monitored: boolean
  filePath: string | null
  fileSize: number | null
  downloadedAt: string | null
  downloadError: string | null
  downloadAttempts: number
}

export type PodcastSearchResult = {
  title: string
  author: string | null
  feedUrl: string
  imageUrl: string | null
  genre: string | null
  episodeCount: number | null
  source: string | null
}

export type MonitorOption = 'all' | 'future' | 'latest' | 'none'

export type CommandStatus = 'queued' | 'started' | 'completed' | 'failed' | 'cancelled'

export type Command = {
  id: number
  name: string
  displayName: string
  itemId: number | null
  trigger: string
  status: CommandStatus
  queued: string
  started: string | null
  ended: string | null
  message: string | null
}

export type ScheduledTask = {
  name: string
  displayName: string
  intervalMinutes: number
  lastExecution: string
  lastStartTime: string | null
  nextExecution: string
  isRunning: boolean
}

export type QueueItem = {
  episodeId: number
  podcastId: number
  podcastTitle: string
  episodeTitle: string
  status: 'downloading' | 'queued'
  size: number | null
  downloaded: number
  started: string | null
  error: string | null
}

export type HistoryEventType =
  | 'added'
  | 'downloadStarted'
  | 'imported'
  | 'downloadFailed'
  | 'fileDeleted'
  | 'refreshFailed'
  | 'importFailed'
  | 'downloadRemoved'
  | 'manuallyImported'
  | 'importUnmatched'
  | 'fileRenamed'

export type HistoryItem = {
  id: number
  date: string
  eventType: HistoryEventType
  mediaType: MediaType
  itemId: number | null
  parentId: number | null
  title: string
  message: string | null
}

export type HistoryPage = {
  page: number
  pageSize: number
  totalRecords: number
  records: HistoryItem[]
}

export type HealthCheck = {
  source: string
  type: 'ok' | 'notice' | 'warning' | 'error'
  message: string
  hint: string | null
}

export type BackupFile = { name: string; type: string; size: number; time: string }

export type LogFile = { filename: string; size: number; lastWriteTime: string }

export type ImportFile = { path: string; relativePath: string; size: number; format: string }

export type WatchFolder = {
  id: number
  path: string
  mediaType: 'book' | 'audiobook'
  accessible: boolean
}

export type WatchedItem = {
  id: number
  path: string
  name: string
  mediaType: 'book' | 'audiobook'
  bookId: number | null
  message: string | null
  date: string
}
