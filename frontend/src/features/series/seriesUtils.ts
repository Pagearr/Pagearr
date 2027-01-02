import type { Book, BookMediaType } from '../books/bookTypes'

export type SeriesSummary = {
  name: string
  mediaType: BookMediaType
  author: string
  books: number
  onDisk: number
}

export const seriesPath = (book: Pick<Book, 'mediaType'>, name: string) =>
  `/series/${book.mediaType}/${encodeURIComponent(name)}`

/** One row per series and media type, from the books in the library. */
export function summarizeSeries(books: Book[]): SeriesSummary[] {
  const series = new Map<string, SeriesSummary>()
  for (const b of books) {
    if (!b.series) continue
    const key = `${b.mediaType}:${b.series.toLowerCase()}`
    const s = series.get(key) ?? {
      name: b.series,
      mediaType: b.mediaType,
      author: b.authorName,
      books: 0,
      onDisk: 0,
    }
    s.books++
    if (b.fileCount > 0) s.onDisk++
    series.set(key, s)
  }
  return [...series.values()].sort((x, y) => x.name.localeCompare(y.name))
}
