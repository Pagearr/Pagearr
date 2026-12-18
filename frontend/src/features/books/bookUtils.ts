import type { BookMediaType, BookQueueStatus } from './bookTypes'

export const mediaLabels = {
  book: { plural: 'Books', singular: 'book', route: '/books' },
  audiobook: { plural: 'Audiobooks', singular: 'audiobook', route: '/audiobooks' },
} satisfies Record<BookMediaType, { plural: string; singular: string; route: string }>

type Kind = 'default' | 'primary' | 'success' | 'warning' | 'danger'

export const queueStatus: Record<BookQueueStatus, [string, Kind]> = {
  queued: ['Queued', 'default'],
  paused: ['Paused', 'warning'],
  downloading: ['Downloading', 'primary'],
  completed: ['Completed', 'success'],
  failed: ['Failed', 'danger'],
  warning: ['Warning', 'warning'],
  importing: ['Importing', 'primary'],
  importBlocked: ['Import blocked', 'danger'],
}

/** Compact age like Sonarr: 5h, 3d, 2y. */
export function formatAge(value: string | null | undefined, now = Date.now()): string {
  if (!value) return '-'
  const hours = Math.max(0, (now - new Date(value).getTime()) / 3_600_000)
  if (hours < 1) return '<1h'
  if (hours < 48) return `${Math.floor(hours)}h`
  const days = hours / 24
  return days < 730 ? `${Math.floor(days)}d` : `${(days / 365).toFixed(1)}y`
}
