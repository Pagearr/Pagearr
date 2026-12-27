import type { Podcast } from '../../api/types'
import type { Book } from '../books/bookTypes'
import { t } from '../../i18n'

export type Totals = {
  label: string
  items: number
  monitored: number
  downloaded: number
  missing: number
  files: number
  size: number
}

const sum = <T>(items: T[], value: (item: T) => number) =>
  items.reduce((total, item) => total + value(item), 0)

function bookTotals(label: string, books: Book[]): Totals {
  return {
    label,
    items: books.length,
    monitored: books.filter((b) => b.monitored).length,
    downloaded: books.filter((b) => b.fileCount > 0).length,
    missing: books.filter((b) => b.monitored && b.fileCount === 0).length,
    files: sum(books, (b) => b.fileCount),
    size: sum(books, (b) => b.sizeOnDisk),
  }
}

/** Largest groups by size on disk; books without files are left out. */
function groups(books: Book[], key: (b: Book) => string) {
  const found = new Map<string, { name: string; items: number; size: number }>()
  for (const book of books.filter((b) => b.fileCount > 0)) {
    const name = key(book)
    const group = found.get(name) ?? { name, items: 0, size: 0 }
    group.items++
    group.size += book.sizeOnDisk
    found.set(name, group)
  }
  return [...found.values()].sort((a, b) => b.size - a.size || a.name.localeCompare(b.name))
}

export function summarize(books: Book[], podcasts: Podcast[]) {
  return {
    totals: [
      bookTotals(
        t('Books'),
        books.filter((b) => b.mediaType === 'book'),
      ),
      bookTotals(
        t('Audiobooks'),
        books.filter((b) => b.mediaType === 'audiobook'),
      ),
      {
        label: t('Podcast Episodes'),
        items: sum(podcasts, (p) => p.episodeCount),
        monitored: sum(podcasts, (p) => p.episodeFileCount + p.monitoredMissingCount),
        downloaded: sum(podcasts, (p) => p.episodeFileCount),
        missing: sum(podcasts, (p) => p.monitoredMissingCount),
        files: sum(podcasts, (p) => p.episodeFileCount),
        size: sum(podcasts, (p) => p.sizeOnDisk),
      },
    ] satisfies Totals[],
    formats: groups(books, (b) => (b.format ?? t('Unknown')).toUpperCase()),
    authors: groups(books, (b) => b.authorName).slice(0, 10),
  }
}
