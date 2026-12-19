import type { ImportFile } from '../../api/types'
import type { BookMediaType } from '../books/bookTypes'

/** Audiobooks: every file of the most common format (parts, chapters). Ebooks: the largest file. */
export function defaultSelection(files: ImportFile[], mediaType: BookMediaType): Set<string> {
  if (files.length === 0) return new Set()
  if (mediaType === 'book') {
    return new Set([files.reduce((a, b) => (b.size > a.size ? b : a)).path])
  }
  const counts = new Map<string, number>()
  files.forEach((f) => counts.set(f.format, (counts.get(f.format) ?? 0) + 1))
  const format = [...counts.entries()].sort((a, b) => b[1] - a[1])[0][0]
  return new Set(files.filter((f) => f.format === format).map((f) => f.path))
}
