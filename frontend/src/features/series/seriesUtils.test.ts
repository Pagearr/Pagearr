import { expect, it } from 'vitest'
import type { Book } from '../books/bookTypes'
import { seriesPath, summarizeSeries } from './seriesUtils'

const book = (series: string | null, mediaType: Book['mediaType'], fileCount: number) =>
  ({ series, mediaType, fileCount, authorName: 'A' }) as Book

it('groups books by series and media type', () => {
  const rows = summarizeSeries([
    book('Red Rising', 'book', 1),
    book('red rising', 'book', 0),
    book('Red Rising', 'audiobook', 0),
    book('Dune', 'book', 1),
    book(null, 'book', 1),
  ])
  expect(rows.map((r) => [r.name, r.mediaType, r.books, r.onDisk])).toEqual([
    ['Dune', 'book', 1, 1],
    ['Red Rising', 'book', 2, 1],
    ['Red Rising', 'audiobook', 1, 0],
  ])
})

it('keeps any name in one part of the address', () => {
  expect(seriesPath({ mediaType: 'book' }, 'Fate/Zero 50%')).toBe(
    '/series/book/Fate%2FZero%2050%25',
  )
})
