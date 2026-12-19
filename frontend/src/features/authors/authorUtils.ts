import type { Book } from '../books/bookTypes'

export type AuthorSummary = {
  id: number
  name: string
  books: number
  audiobooks: number
  onDisk: number
  missing: number
  size: number
}

/** One row per author, counting ebooks and audiobooks separately. */
export function summarizeAuthors(books: Book[]): AuthorSummary[] {
  const authors = new Map<number, AuthorSummary>()
  for (const b of books) {
    const a = authors.get(b.authorId) ?? {
      id: b.authorId,
      name: b.authorName,
      books: 0,
      audiobooks: 0,
      onDisk: 0,
      missing: 0,
      size: 0,
    }
    if (b.mediaType === 'audiobook') a.audiobooks++
    else a.books++
    if (b.fileCount > 0) a.onDisk++
    else if (b.monitored) a.missing++
    a.size += b.sizeOnDisk
    authors.set(b.authorId, a)
  }
  return [...authors.values()].sort((x, y) => x.name.localeCompare(y.name))
}
