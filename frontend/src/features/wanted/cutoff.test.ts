import { describe, expect, it } from 'vitest'
import type { Book } from '../books/bookTypes'
import { summarizeAuthors } from '../authors/authorUtils'
import { isCutoffUnmet } from './cutoff'

const book = (over: Partial<Book>): Book =>
  ({
    id: 1,
    authorId: 1,
    authorName: 'A',
    mediaType: 'book',
    title: 'T',
    monitored: true,
    fileCount: 1,
    sizeOnDisk: 10,
    format: 'pdf',
    qualityProfileId: 1,
    ...over,
  }) as Book

const profile = { id: 1, name: 'P', formats: 'epub,pdf', cutoff: 'epub', upgradeAllowed: true }

describe('wanted', () => {
  it('flags books below the cutoff that may be upgraded', () => {
    expect(isCutoffUnmet(book({}), profile)).toBe(true)
    expect(isCutoffUnmet(book({ format: 'epub' }), profile)).toBe(false)
    expect(isCutoffUnmet(book({}), { ...profile, upgradeAllowed: false })).toBe(false)
    expect(isCutoffUnmet(book({ fileCount: 0 }), profile)).toBe(false)
  })

  it('summarizes authors across media types', () => {
    const [a] = summarizeAuthors([
      book({ id: 1 }),
      book({ id: 2, mediaType: 'audiobook', fileCount: 0, sizeOnDisk: 0 }),
    ])
    expect(a).toMatchObject({ books: 1, audiobooks: 1, onDisk: 1, missing: 1, size: 10 })
  })
})
