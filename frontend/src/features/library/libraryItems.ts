import type { Podcast } from '../../api/types'
import { plainText } from '../../utils/text'
import type { Book } from '../books/bookTypes'
import { t } from '../../i18n'

export type LibraryState = 'downloaded' | 'downloading' | 'missing' | 'unmonitored'

/** One poster, row or overview in a library. Books, audiobooks and podcasts all become this. */
export type LibraryItem = {
  id: number
  title: string
  author: string
  year: number | null
  meta: string
  overview: string
  cover: string
  monitored: boolean
  state: LibraryState
  /** Text of the status pill. */
  badge: string
  problem?: string
  have: number
  total: number
  size: number
  added: string
  /** Comma-separated, only for books. */
  tags?: string
  format?: string
}

export function bookState(book: Book, downloading: boolean): LibraryState {
  if (downloading) return 'downloading'
  if (book.fileCount > 0) return 'downloaded'
  return book.monitored ? 'missing' : 'unmonitored'
}

const stateText: Record<LibraryState, string> = {
  downloaded: t('Downloaded'),
  downloading: t('Downloading'),
  missing: t('Missing'),
  unmonitored: t('Unmonitored'),
}

export function bookItem(book: Book, cover: string, downloading: boolean): LibraryItem {
  const state = bookState(book, downloading)
  return {
    id: book.id,
    title: book.title,
    author: book.authorName,
    year: book.year,
    meta: [book.authorName, book.year].filter(Boolean).join(' · '),
    overview: plainText(book.description),
    cover,
    monitored: book.monitored,
    state,
    badge: state === 'downloaded' && book.format ? book.format : stateText[state],
    have: book.fileCount > 0 ? 1 : 0,
    total: 1,
    size: book.sizeOnDisk,
    added: book.added,
    tags: book.tags,
    format: book.format ?? '',
  }
}

export function podcastItem(podcast: Podcast, cover: string): LibraryItem {
  const state = !podcast.monitored
    ? 'unmonitored'
    : podcast.monitoredMissingCount > 0
      ? 'missing'
      : 'downloaded'
  return {
    id: podcast.id,
    title: podcast.title,
    author: podcast.author ?? '',
    year: null,
    meta: t('{files}/{count} episodes', {
      files: podcast.episodeFileCount,
      count: podcast.episodeCount,
    }),
    overview: plainText(podcast.description),
    cover,
    monitored: podcast.monitored,
    state,
    badge: podcast.lastRefreshError
      ? t('Feed error')
      : state === 'missing'
        ? t('{count} missing', { count: podcast.monitoredMissingCount })
        : state === 'downloaded'
          ? t('Up to date')
          : stateText[state],
    problem: podcast.lastRefreshError ?? undefined,
    have: podcast.episodeFileCount,
    total: podcast.episodeCount,
    size: podcast.sizeOnDisk,
    added: podcast.added,
  }
}

/** "The Hobbit" sorts under H, like Sonarr's sortTitle. */
export const sortTitle = (title: string) => title.replace(/^(the|an?)\s+/i, '').trim() || title

/** Letter in the jump bar; everything that is not a letter goes under #. */
export function jumpLetter(title: string): string {
  const letter = sortTitle(title)
    .charAt(0)
    .toUpperCase()
    .replace(/[ÀÁÂÃÄ]/, 'A')
    .replace(/[ÈÉÊË]/, 'E')
    .replace(/[ÒÓÔÕÖ]/, 'O')
    .replace(/[ÙÚÛÜ]/, 'U')
  return /\p{L}/u.test(letter) ? letter : '#'
}

export type SortKey = 'title' | 'author' | 'year' | 'state' | 'size' | 'added'
export type FilterKey = 'all' | 'monitored' | 'unmonitored' | 'downloaded' | 'missing'

export const ruleFields = {
  title: t('Title'),
  author: t('Author'),
  year: t('Year'),
  state: t('Status'),
  format: t('Format'),
  tags: t('Tag'),
} as const
export const ruleTests = {
  contains: 'contains',
  notContains: t('does not contain'),
  is: 'is',
  isNot: t('is not'),
  min: t('is at least'),
  max: t('is at most'),
} as const
export type FilterRule = {
  field: keyof typeof ruleFields
  test: keyof typeof ruleTests
  value: string
}
/** A saved filter, like Sonarr's custom filters: every rule must match. */
export type CustomFilter = { name: string; rules: FilterRule[] }

export function matchesRule(item: LibraryItem, { field, test, value }: FilterRule): boolean {
  const wanted = value.trim().toLowerCase()
  if (test === 'min' || test === 'max') {
    const actual = Number.parseFloat(String(item[field] ?? ''))
    return test === 'min' ? actual >= Number(wanted) : actual <= Number(wanted)
  }
  const text = String(item[field] ?? '').toLowerCase()
  // A book can have several tags; "is" means one of them.
  const equal = field === 'tags' ? text.split(',').includes(wanted) : text === wanted
  if (test === 'is') return equal
  if (test === 'isNot') return !equal
  return text.includes(wanted) === (test === 'contains')
}

const stateOrder: LibraryState[] = ['downloading', 'missing', 'unmonitored', 'downloaded']

const byTitle = (a: LibraryItem, b: LibraryItem) =>
  sortTitle(a.title).localeCompare(sortTitle(b.title), undefined, { numeric: true })

const compare: Record<SortKey, (a: LibraryItem, b: LibraryItem) => number> = {
  title: byTitle,
  author: (a, b) => a.author.localeCompare(b.author),
  year: (a, b) => (a.year ?? 0) - (b.year ?? 0),
  state: (a, b) => stateOrder.indexOf(a.state) - stateOrder.indexOf(b.state),
  size: (a, b) => a.size - b.size,
  added: (a, b) => a.added.localeCompare(b.added),
}

const matches: Record<FilterKey, (i: LibraryItem) => boolean> = {
  all: () => true,
  monitored: (i) => i.monitored,
  unmonitored: (i) => !i.monitored,
  downloaded: (i) => i.state === 'downloaded',
  missing: (i) => i.state === 'missing',
}

export function arrange(
  items: LibraryItem[],
  sort: SortKey,
  descending: boolean,
  filter: FilterKey | CustomFilter,
): LibraryItem[] {
  const shown =
    typeof filter === 'string'
      ? matches[filter]
      : (i: LibraryItem) => filter.rules.every((rule) => matchesRule(i, rule))
  const direction = descending ? -1 : 1
  return items.filter(shown).sort((a, b) => direction * compare[sort](a, b) || byTitle(a, b))
}
