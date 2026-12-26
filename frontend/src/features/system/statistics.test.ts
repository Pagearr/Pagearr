import { expect, it } from 'vitest'
import type { Podcast } from '../../api/types'
import type { Book } from '../books/bookTypes'
import { summarize } from './statistics'

const book = (rest: Partial<Book>) =>
  ({
    mediaType: 'book',
    authorName: 'A',
    monitored: true,
    fileCount: 0,
    sizeOnDisk: 0,
    format: null,
    ...rest,
  }) as Book

it('adds up the library', () => {
  const { totals, formats, authors } = summarize(
    [
      book({ fileCount: 1, sizeOnDisk: 5, format: 'epub' }),
      book({}),
      book({ monitored: false, authorName: 'C' }),
      book({
        mediaType: 'audiobook',
        fileCount: 12,
        sizeOnDisk: 100,
        format: 'mp3',
        authorName: 'B',
      }),
    ],
    [{ episodeCount: 9, episodeFileCount: 2, monitoredMissingCount: 1, sizeOnDisk: 7 } as Podcast],
  )
  expect(totals[0]).toMatchObject({ items: 3, monitored: 2, downloaded: 1, missing: 1, files: 1 })
  expect(totals[1]).toMatchObject({ items: 1, files: 12, size: 100 })
  expect(totals[2]).toMatchObject({ items: 9, downloaded: 2, missing: 1, size: 7 })
  expect(formats.map((f) => f.name)).toEqual(['MP3', 'EPUB'])
  expect(authors).toEqual([
    { name: 'B', items: 1, size: 100 },
    { name: 'A', items: 1, size: 5 },
  ])
})
