import type { BookMediaType, BookQueueStatus } from './bookTypes'
import { t } from '../../i18n'

export const mediaLabels = {
  book: { plural: t('Books'), singular: t('book'), route: '/books' },
  audiobook: { plural: t('Audiobooks'), singular: t('audiobook'), route: '/audiobooks' },
} satisfies Record<BookMediaType, { plural: string; singular: string; route: string }>

/** One item of each kind, as a word on its own. */
export const mediaNames = { book: t('Book'), audiobook: t('Audiobook'), podcast: t('Podcast') }

type Kind = 'default' | 'primary' | 'success' | 'warning' | 'danger'

export const queueStatus: Record<BookQueueStatus, [string, Kind]> = {
  queued: [t('Queued'), 'default'],
  paused: [t('Paused'), 'warning'],
  downloading: [t('Downloading'), 'primary'],
  completed: [t('Completed'), 'success'],
  failed: [t('Failed'), 'danger'],
  warning: [t('Warning'), 'warning'],
  importing: [t('Importing'), 'primary'],
  importBlocked: [t('Import blocked'), 'danger'],
}

/** Compact age like Sonarr: 5h, 3d, 2y. */
export function formatAge(value: string | null | undefined, now = Date.now()): string {
  if (!value) return '-'
  const hours = Math.max(0, (now - new Date(value).getTime()) / 3_600_000)
  if (hours < 1) return t('<1h')
  if (hours < 48) return t('{h}h', { h: Math.floor(hours) })
  const days = hours / 24
  return days < 730 ? t('{d}d', { d: Math.floor(days) }) : t('{y}y', { y: (days / 365).toFixed(1) })
}

export const formatRuntime = (minutes: number) =>
  t('{hours} h {minutes} min', { hours: Math.floor(minutes / 60), minutes: minutes % 60 })
