export type ProviderKind = 'indexer' | 'downloadclient' | 'notification' | 'metadata'

export type FieldSchema = {
  order: number
  name: string
  label: string
  type: 'textbox' | 'password' | 'number' | 'checkbox' | 'select' | 'url'
  value: unknown
  helpText: string | null
  advanced: boolean
  required: boolean
  selectOptions: { value: string | number; label: string }[] | null
  placeholder: string | null
}

export type ProviderResource = {
  id: number
  name: string
  implementation: string
  implementationName: string
  infoLink: string | null
  enabled: boolean
  priority: number
  lastError: string | null
  disabledUntil: string | null
  fields: FieldSchema[]
  protocol: 'usenet' | 'torrent' | null
  enableRss: boolean
  enableAutomaticSearch: boolean
  enableInteractiveSearch: boolean
  /** 0 = any download client. */
  downloadClientId: number
  removeCompletedDownloads: boolean
  removeFailedDownloads: boolean
  tags: string
  /** Only present in /schema results. */
  presets?: { name: string; fields: FieldSchema[] }[]
}

export type ProviderInput = {
  name: string
  implementation: string
  enabled: boolean
  priority: number
  fields: Record<string, unknown>
  enableRss?: boolean
  enableAutomaticSearch?: boolean
  enableInteractiveSearch?: boolean
  downloadClientId?: number
  removeCompletedDownloads?: boolean
  removeFailedDownloads?: boolean
  tags?: string
}

export type ProviderExtras = Omit<
  ProviderInput,
  'name' | 'implementation' | 'enabled' | 'priority' | 'fields'
>

export type IndexerOptions = {
  minimumAgeMinutes: number
  retentionDays: number
  maximumSizeMb: number
  /** 0 = off. */
  rssSyncIntervalMinutes: number
}
export type DownloadClientOptions = {
  enableCompletedDownloadHandling: boolean
  autoRedownloadFailed: boolean
}

export type TestResult = { isValid: boolean; message: string | null }

export type MediaKind = 'book' | 'audiobook'

export type QualityProfile = {
  id: number
  name: string
  mediaType: MediaKind
  /** Comma-separated, most preferred first. */
  formats: string
  cutoff: string
  upgradeAllowed: boolean
  minSizeMb: number | null
  maxSizeMb: number | null
  /** "any" or an ISO 639-1 code. */
  language: string
  /** Custom format scores, "id:score,id:score". */
  formatScores: string
  minFormatScore: number
  cutoffFormatScore: number
}

export type QualityProfileInput = Omit<QualityProfile, 'id'>

export type Language = { code: string; value: string }

export type ReleaseProfile = {
  id: number
  name: string
  enabled: boolean
  /** Comma-separated terms; /like this/ is a regex. */
  required: string
  ignored: string
  mediaType: MediaKind | null
  /** 0 = all indexers. */
  indexerId: number
  tags: string
}

export type ReleaseProfileInput = Omit<ReleaseProfile, 'id'>

export type BackupOptions = { intervalDays: number; retentionDays: number }
