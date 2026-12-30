export type BookMediaType = 'book' | 'audiobook'

export type Book = {
  id: number
  authorId: number
  authorName: string
  authorForeignId: string | null
  mediaType: BookMediaType
  title: string
  foreignId: string
  isbn: string | null
  year: number | null
  description: string | null
  language: string | null
  series: string | null
  path: string
  monitored: boolean
  qualityProfileId: number
  added: string
  lastSearch: string | null
  fileCount: number
  sizeOnDisk: number
  format: string | null
  tags: string
  /** yyyy-MM-dd, null when only the year is known. */
  releaseDate: string | null
  /** Separated by commas. */
  narrators: string | null
  runtimeMinutes: number | null
  imageUrl: string | null
}

export type BookMetadata = {
  foreignId: string
  title: string
  authors: { foreignId: string; name: string }[]
  year: number | null
  isbns: string[]
  description: string | null
  coverUrl: string | null
  language: string | null
  series: string | null
  source: string
  narrators: string[]
  runtimeMinutes: number | null
  releaseDate: string | null
}

export type BookFile = {
  id: number
  bookId: number
  path: string
  size: number
  format: string | null
  dateAdded: string
}

export type QualityProfile = {
  id: number
  name: string
  mediaType: string
}

export type ReleaseInfo = {
  guid: string
  title: string
  downloadUrl: string
  infoUrl: string | null
  size: number
  publishDate: string | null
  protocol: string
  seeders: number | null
  peers: number | null
  indexer: string
  indexerId: number
}

export type ReleaseDecision = {
  release: ReleaseInfo
  format: string | null
  rejections: string[]
  score: number
  customFormats: string[]
  approved: boolean
}

export type ReleaseSearchResult = { decisions: ReleaseDecision[]; errors: string[] }

export type BookQueueStatus =
  | 'queued'
  | 'paused'
  | 'downloading'
  | 'completed'
  | 'failed'
  | 'warning'
  | 'importing'
  | 'importBlocked'

export type BookQueueItem = {
  id: number
  bookId: number
  mediaType: BookMediaType
  bookTitle: string
  authorName: string
  title: string
  indexer: string
  protocol: string
  client: string
  status: BookQueueStatus
  size: number
  remaining: number
  message: string | null
  grabbed: string
  bytesPerSecond: number | null
  etaSeconds: number | null
  canPause: boolean
}
